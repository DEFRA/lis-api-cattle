// <copyright file="MoveBundleHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Data.Locking;
using Defra.Livestock.Api.Extensions;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Applies a queued move bundle to LIS, which is the primary record of where each animal is, and then sends the
/// moves LIS accepted to CTS as one Movement request (LREG-1061). It is safe to run for the same message more than
/// once, and on several instances at the same time.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>Under a lock on the bundle's animals, in one transaction: the bundle is stored as a move submission (keyed
/// by the submission ID, so a redelivered message is not applied twice), each animal is checked and its journey is
/// started or confirmed, its current holding is updated, a death makes the animal and its ear tag dead, and the CTS
/// request for the accepted moves is stored. A rejected animal is recorded on the submission with its LIS code and
/// is not sent to CTS.</item>
/// <item>Under a lock on the submission, the stored request is sent when the bundle has no CTS outcome yet. The
/// outcome is saved against the submission and against each side of a journey the bundle reported.</item>
/// </list>
/// A CTS outcome never changes LIS: CTS is only fed until it is retired, so a CTS rejection leaves the moves applied
/// with their CTS state failed, for reconciling. A database failure, or a transient CTS failure, is thrown, so the
/// message stays on the queue and is tried again.
/// </remarks>
public partial class MoveBundleHandler(
    DbContext dbContext,
    ISubmissionLocker submissionLocker,
    IAnimalLocker animalLocker,
    ICtsWebClient ctsWebClient,
    TimeProvider timeProvider,
    ILogger<MoveBundleHandler> logger)
    : IMoveBundleHandler
{
    private readonly ICtsWebClient ctsWebClient = ctsWebClient.ThrowIfNull();
    private readonly TimeProvider timeProvider = timeProvider.ThrowIfNull();

    /// <summary>
    /// Initializes a new instance of the <see cref="MoveBundleHandler"/> class with the read-write context.
    /// </summary>
    /// <param name="dbContext">The read-write Postgres context.</param>
    /// <param name="submissionLocker">Locks a submission row.</param>
    /// <param name="animalLocker">Locks animal rows.</param>
    /// <param name="ctsWebClient">The CTSWeb client.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public MoveBundleHandler(
        CattleDbContext dbContext,
        ISubmissionLocker submissionLocker,
        IAnimalLocker animalLocker,
        ICtsWebClient ctsWebClient,
        TimeProvider timeProvider,
        ILogger<MoveBundleHandler> logger)
        : this((DbContext)dbContext, submissionLocker, animalLocker, ctsWebClient, timeProvider, logger)
    {
    }

    /// <inheritdoc />
    public async Task<MoveBundleOutcome> HandleAsync(MoveBundleMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(message.Bundle);

        // A retrying execution strategy rejects a transaction it does not own, so each step runs as one retriable unit.
        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(ct => ApplyAsync(message, ct), cancellationToken);
        return await strategy.ExecuteAsync(ct => SendAsync(message.SubmissionId, ct), cancellationToken);
    }

    private static MoveBundleRequest Copy(MoveBundleRequest bundle, List<AnimalMoveRequest> animals) => new()
    {
        ClientReference = bundle.ClientReference,
        Holding = bundle.Holding,
        SubmittedBy = bundle.SubmittedBy,
        Direction = bundle.Direction,
        Reason = bundle.Reason,
        Animals = animals,
    };

    private async Task ApplyAsync(MoveBundleMessage message, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();

        var bundle = message.Bundle;
        var rows = CtsMovementRequestBuilder.OrderedAnimals(bundle);
        var earTags = rows.Select(r => r.EarTag).Distinct(StringComparer.Ordinal).ToList();

        await using var animalLock = await animalLocker.LockAsync(dbContext, earTags, cancellationToken);

        if (await dbContext.Set<Submission>().AnyAsync(s => s.Id == message.SubmissionId, cancellationToken))
        {
            LogBundleAlreadyApplied(message.SubmissionId);
            await animalLock.CommitAsync(cancellationToken);
            return;
        }

        var apply = await MoveBundleApplication.LoadAsync(dbContext, message, earTags, timeProvider.GetUtcNow(), cancellationToken);
        foreach (var (earTag, animal) in rows)
        {
            apply.Animal(earTag, animal);
        }

        await RecordEarTagDeathsAsync(apply.Died, apply.Submission.SubmittedBy, cancellationToken);

        if (apply.Accepted.Count > 0)
        {
            var accepted = Copy(bundle, apply.Accepted);
            apply.Submission.RecordCtsRequest(
                CtsMovementRequestBuilder.TxnIdFor(message.SubmissionId),
                CtsMovementRequestBuilder.Operation,
                CtsMovementRequestBuilder.Build(message.SubmissionId, accepted, timeProvider.GetUtcNow()));
        }
        else
        {
            apply.Submission.MarkAsError();
        }

        await dbContext.Set<Submission>().AddAsync(apply.Submission, cancellationToken);
        await dbContext.Set<Movement>().AddRangeAsync(apply.NewMovements, cancellationToken);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            await animalLock.CommitAsync(cancellationToken);
            LogBundleApplied(message.SubmissionId, bundle.ClientReference, apply.Accepted.Count, rows.Count - apply.Accepted.Count, apply.Died.Count);
        }
        catch (DbUpdateException)
        {
            if (!await AppliedByAnotherInstanceAsync(message.SubmissionId, cancellationToken))
            {
                throw;
            }

            // Another instance applied the same message first (a redelivery racing this one, for a bundle whose
            // animals LIS does not know, so there were no animal rows to lock).
            LogBundleAlreadyApplied(message.SubmissionId);
        }
    }

    /// <summary>
    /// The animal's status drives its ear tag: each animal that died in this bundle has its used ear tag made dead.
    /// A tag LIS does not hold, or that is not in use, is left as it is.
    /// </summary>
    private async Task RecordEarTagDeathsAsync(List<Animal> died, string changedBy, CancellationToken cancellationToken)
    {
        if (died.Count == 0)
        {
            return;
        }

        var tags = died.Select(a => EarTag.Normalise(a.EarTag)).ToList();
        var earTags = await dbContext.Set<EarTag>()
            .Where(t => tags.Contains(t.Tag))
            .ToListAsync(cancellationToken);

        foreach (var earTag in earTags)
        {
            if (earTag.Status == EarTagStatus.Used)
            {
                earTag.RecordDeath("death move", changedBy);
            }
            else
            {
                LogEarTagNotMadeDead(earTag.Tag, earTag.Status);
            }
        }
    }

    private async Task<bool> AppliedByAnotherInstanceAsync(Guid submissionId, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        return await dbContext.Set<Submission>().AnyAsync(s => s.Id == submissionId, cancellationToken);
    }

    private async Task<MoveBundleOutcome> SendAsync(Guid submissionId, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();

        await using var submissionLock = await submissionLocker.LockAsync(dbContext, submissionId, cancellationToken);
        if (!submissionLock.Found)
        {
            throw new InvalidOperationException($"Move bundle {submissionId} was not found after it was applied.");
        }

        var submission = await dbContext.Set<Submission>()
            .Include(s => s.CtsRequest)
            .SingleAsync(s => s.Id == submissionId, cancellationToken);

        if (submission.CtsRequest is null)
        {
            LogNothingToSend(submissionId);
            await submissionLock.CommitAsync(cancellationToken);
            return MoveBundleOutcome.NothingToSend;
        }

        if (submission.HasCtsOutcome)
        {
            // A redelivered message for a bundle that was already sent (or failed): nothing more to do.
            LogBundleAlreadyHasCtsOutcome(submissionId, submission.Status);
            await submissionLock.CommitAsync(cancellationToken);
            return MoveBundleOutcome.AlreadyHandled;
        }

        var request = submission.CtsRequest;
        var result = await ctsWebClient.SubmitAsync(request.Operation, request.Payload, cancellationToken);

        if (!result.IsAccepted && result.IsTransient)
        {
            // Nothing is saved, so the lock is released with the bundle still unsent, and the redelivered message
            // sends the same stored request again.
            throw new ServiceUnavailableException(
                $"CTS could not take move bundle {submissionId} ({result.ErrorCode}: {result.ErrorText}).",
                new InvalidOperationException(result.ErrorText ?? result.ErrorCode));
        }

        var now = timeProvider.GetUtcNow();
        var movements = await dbContext.Set<Movement>()
            .Where(m => m.OffSubmissionId == submissionId || m.OnSubmissionId == submissionId)
            .ToListAsync(cancellationToken);

        MoveBundleOutcome outcome;
        string? ctsError = null;
        if (result.IsAccepted)
        {
            submission.MarkAsSentToCts(result.ReceiptNumber!.Value, now);
            outcome = MoveBundleOutcome.Sent;
        }
        else
        {
            var errorCode = result.ErrorCode ?? CtsSubmitResult.InvalidResponseCode;
            var errorText = result.ErrorText ?? "CTS did not accept the request.";
            submission.MarkAsCtsFailed(errorCode, errorText);
            ctsError = $"{errorCode}: {errorText}";
            outcome = errorCode == CtsSubmitResult.AlreadySubmittedExNum ? MoveBundleOutcome.AlreadySubmitted : MoveBundleOutcome.Rejected;
        }

        foreach (var movement in movements)
        {
            movement.RecordCtsOutcome(submissionId, result.IsAccepted, ctsError, now);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await submissionLock.CommitAsync(cancellationToken);

        switch (outcome)
        {
            case MoveBundleOutcome.Sent:
                LogMoveBundleSentToCts(submissionId, submission.ClientReference, result.ReceiptNumber!.Value, movements.Count);
                break;
            case MoveBundleOutcome.AlreadySubmitted:
                // CTS already has this transaction, but the receipt was never stored (the instance stopped between
                // sending and saving). The receipt cannot be recovered, so the bundle needs reconciling by hand.
                LogMoveBundleNeedsReconciliation(submissionId, request.TxnId);
                break;
            default:
                LogMoveBundleRejectedByCts(submissionId, submission.ClientReference, result.ErrorCode, result.ErrorText);
                break;
        }

        return outcome;
    }
}
