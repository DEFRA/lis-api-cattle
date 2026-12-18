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
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Applies a queued move bundle to LIS, which is the primary record of where each animal is (LREG-1061). It is safe
/// to run for the same message more than once, and on several instances at the same time.
/// </summary>
/// <remarks>
/// Under a lock on the bundle's animals, in one transaction: the bundle is stored as a move submission (keyed by the
/// submission ID, so a redelivered message is not applied twice), each animal is checked and its journey is started
/// or confirmed, its current holding is updated, and a death makes the animal and its ear tag dead. A rejected
/// animal is recorded on the submission with its LIS code. CTS is told about the moves LIS accepted through the
/// cattle events, after this returns (Integrations.Cts); its answer never changes LIS. A database failure is thrown,
/// so the message stays on the queue and is tried again.
/// </remarks>
public partial class MoveBundleHandler(
    DbContext dbContext,
    IAnimalLocker animalLocker,
    TimeProvider timeProvider,
    ILogger<MoveBundleHandler> logger)
    : IMoveBundleHandler
{
    private readonly TimeProvider timeProvider = timeProvider.ThrowIfNull();

    /// <summary>
    /// Initializes a new instance of the <see cref="MoveBundleHandler"/> class with the read-write context.
    /// </summary>
    /// <param name="dbContext">The read-write Postgres context.</param>
    /// <param name="animalLocker">Locks animal rows.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public MoveBundleHandler(
        CattleDbContext dbContext,
        IAnimalLocker animalLocker,
        TimeProvider timeProvider,
        ILogger<MoveBundleHandler> logger)
        : this((DbContext)dbContext, animalLocker, timeProvider, logger)
    {
    }

    /// <inheritdoc />
    public async Task<MoveBundleOutcome> HandleAsync(MoveBundleMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(message.Bundle);

        // A retrying execution strategy rejects a transaction it does not own, so the apply runs as one retriable unit.
        var strategy = dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(ct => ApplyAsync(message, ct), cancellationToken);
    }

    /// <summary>
    /// The bundle's animals in a stable order (by ear tag, then move date), each with its normalised ear tag.
    /// </summary>
    /// <param name="bundle">The move bundle.</param>
    /// <returns>The animals in order.</returns>
    internal static IReadOnlyList<(string EarTag, AnimalMoveRequest Animal)> OrderedAnimals(MoveBundleRequest bundle) =>
        bundle.Animals
            .Select(a => (EarTag: CtsFormat.EarTag(a.EarTag) ?? throw new InvalidOperationException("The move bundle has an animal without an ear tag."), Animal: a))
            .OrderBy(a => a.EarTag, StringComparer.Ordinal)
            .ThenBy(a => a.Animal.DateOfMove)
            .ToList();

    private async Task<MoveBundleOutcome> ApplyAsync(MoveBundleMessage message, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();

        var bundle = message.Bundle;
        var rows = OrderedAnimals(bundle);
        var earTags = rows.Select(r => r.EarTag).Distinct(StringComparer.Ordinal).ToList();

        await using var animalLock = await animalLocker.LockAsync(dbContext, earTags, cancellationToken);

        if (await dbContext.Set<Submission>().AnyAsync(s => s.Reference == message.SubmissionId, cancellationToken))
        {
            LogBundleAlreadyApplied(message.SubmissionId);
            await animalLock.CommitAsync(cancellationToken);
            return MoveBundleOutcome.AlreadyApplied;
        }

        var apply = await MoveBundleApplication.LoadAsync(dbContext, message, earTags, timeProvider.GetUtcNow(), cancellationToken);
        foreach (var (earTag, animal) in rows)
        {
            apply.Animal(earTag, animal);
        }

        await RecordEarTagDeathsAsync(apply.Died, apply.Submission.SubmittedBy, cancellationToken);

        if (apply.Accepted.Count == 0)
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
            return apply.Accepted.Count > 0 ? MoveBundleOutcome.Applied : MoveBundleOutcome.AllRejected;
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
            return MoveBundleOutcome.AlreadyApplied;
        }
    }

    /// <summary>
    /// The animal's status drives its ear tag: each animal that died in this bundle has its used ear tag made dead.
    /// The tag is the issued tag its current identity links to. A tag LIS did not issue, or that is not in use, is
    /// left as it is.
    /// </summary>
    private async Task RecordEarTagDeathsAsync(List<Animal> died, string changedBy, CancellationToken cancellationToken)
    {
        if (died.Count == 0)
        {
            return;
        }

        var ids = died.Select(a => a.CurrentIdentity?.EarTagId).OfType<long>().ToList();
        var earTags = await dbContext.Set<EarTag>()
            .Where(t => ids.Contains(t.Id))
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
        return await dbContext.Set<Submission>().AnyAsync(s => s.Reference == submissionId, cancellationToken);
    }
}
