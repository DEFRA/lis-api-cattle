// <copyright file="CtsSubmitter.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

using Defra.Livestock.Integrations.Cts.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Sends what LIS recorded for one submission to CTS. It is safe to run for the same message more than once, and on
/// several instances at the same time.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>The request is built from the event and stored in <c>cts.requests</c>, once per submission and kind.</item>
/// <item>Under a lock on the request row, a request that has not been accepted is sent. The receipt, or CTS's
/// rejection, is saved before the lock is released. When CTS cannot take it for now, nothing is saved and the
/// message is tried again.</item>
/// <item>The outcome is recorded on LIS's records, and a sent request gets a delayed message to fetch its results.
/// Both are repeated on every delivery, so a failure after the save is made good by the retried message.</item>
/// </list>
/// </remarks>
public sealed partial class CtsSubmitter(
    CtsDbContext dbContext,
    ICtsWebClient cts,
    ICtsQueue queue,
    ICtsOutcomeRecorder recorder,
    TimeProvider timeProvider,
    ILogger<CtsSubmitter> logger)
{
    /// <summary>Sends the event's request to CTS, unless it has been sent already.</summary>
    /// <param name="message">The message.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the outcome is recorded.</returns>
    /// <exception cref="CtsUnavailableException">CTS could not take the request for now.</exception>
    public async Task SubmitAsync(SubmitToCts message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        // A retrying execution strategy rejects a transaction it does not own, so each step runs as one retriable unit.
        var strategy = dbContext.Database.CreateExecutionStrategy();
        var requestId = await strategy.ExecuteAsync(ct => StoreAsync(message, ct), cancellationToken);
        var request = await strategy.ExecuteAsync(ct => SendAsync(requestId, ct), cancellationToken);

        switch (request.Status)
        {
            case CtsRequestStatuses.Sent:
                await RecordAsync(request, CtsRowStatuses.Sent, [], cancellationToken);
                await queue.FetchResultsLaterAsync(new FetchCtsResults { RequestId = request.Id, SubmissionId = request.SubmissionId }, cancellationToken);
                break;

            case CtsRequestStatuses.Failed:
                await RecordAsync(request, CtsRowStatuses.Failed, [new CtsCause(request.ErrorCode!, request.ErrorText!, null, null)], cancellationToken);
                break;
        }
    }

    /// <summary>Builds the request from the event.</summary>
    /// <param name="message">The message.</param>
    /// <param name="requestTimeStamp">The request time stamp.</param>
    /// <returns>The request XML.</returns>
    internal static string Build(SubmitToCts message, DateTimeOffset requestTimeStamp) => message.Kind switch
    {
        CtsRequestKinds.Births => CtsBirthRequestBuilder.Build(Required(message.Births, message), requestTimeStamp),
        CtsRequestKinds.Moves => CtsMovementRequestBuilder.Build(Required(message.Moves, message), requestTimeStamp),
        CtsRequestKinds.Deaths => CtsMovementRequestBuilder.Build(Required(message.Deaths, message), requestTimeStamp),
        _ => throw new InvalidOperationException($"'{message.Kind}' is not a CTS request kind."),
    };

    private static T Required<T>(T? value, SubmitToCts message)
        where T : class =>
        value ?? throw new InvalidOperationException($"The CTS {message.Kind} message for submission {message.SubmissionId} carries no {message.Kind}.");

    private async Task<Guid> StoreAsync(SubmitToCts message, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();

        if (await FindAsync(message, cancellationToken) is { } existing)
        {
            return existing;
        }

        var request = new CtsRequest(
            message.SubmissionId,
            message.Kind,
            CtsBirthRequestBuilder.TxnIdFor(message.SubmissionId),
            Build(message, timeProvider.GetUtcNow()),
            timeProvider.GetUtcNow());
        dbContext.Requests.Add(request);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            LogRequestStored(message.Kind, message.SubmissionId, request.Id);
            return request.Id;
        }
        catch (DbUpdateException)
        {
            // Another delivery of the same message stored it first.
            dbContext.ChangeTracker.Clear();
            return await FindAsync(message, cancellationToken) ?? throw new InvalidOperationException($"The CTS {message.Kind} request for submission {message.SubmissionId} could not be stored.");
        }
    }

    private async Task<Guid?> FindAsync(SubmitToCts message, CancellationToken cancellationToken) =>
        await dbContext.Requests
            .Where(r => r.SubmissionId == message.SubmissionId && r.Kind == message.Kind)
            .Select(r => (Guid?)r.Id)
            .SingleOrDefaultAsync(cancellationToken);

    private async Task<CtsRequest> SendAsync(Guid requestId, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // FOR UPDATE (without SKIP LOCKED) waits for another instance's send, then sees what it committed.
        var request = await dbContext.Requests
            .FromSql($"SELECT * FROM cts.requests WHERE id = {requestId} FOR UPDATE")
            .SingleAsync(cancellationToken);

        if (request.Status != CtsRequestStatuses.Pending)
        {
            LogAlreadySent(request.Kind, request.SubmissionId, request.Status);
            await transaction.CommitAsync(cancellationToken);
            return request;
        }

        var result = await cts.SubmitAsync(request.Operation, request.Payload, cancellationToken);
        if (!result.IsAccepted && result.IsTransient)
        {
            // Nothing is saved, so the redelivered message sends the same stored request again.
            throw new CtsUnavailableException($"CTS could not take the {request.Kind} of submission {request.SubmissionId} ({result.ErrorCode}: {result.ErrorText}).");
        }

        var now = timeProvider.GetUtcNow();
        if (result.IsAccepted)
        {
            request.MarkSent(result.ReceiptNumber!.Value, now);
        }
        else
        {
            request.MarkFailed(result.ErrorCode ?? CtsSubmitResult.InvalidResponseCode, result.ErrorText ?? "CTS did not accept the request.", now);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        if (result.IsAccepted)
        {
            LogSent(request.Kind, request.SubmissionId, result.ReceiptNumber!.Value);
        }
        else if (result.ErrorCode == CtsSubmitResult.AlreadySubmittedExNum)
        {
            // CTS already has this transaction, but its receipt was never stored (the instance stopped between
            // sending and saving). The receipt cannot be recovered, so the request needs reconciling by hand.
            LogNeedsReconciliation(request.Kind, request.SubmissionId, request.TxnId);
        }
        else
        {
            LogRejected(request.Kind, request.SubmissionId, result.ErrorCode, result.ErrorText);
        }

        return request;
    }

    private Task RecordAsync(CtsRequest request, string status, IReadOnlyList<CtsCause> causes, CancellationToken cancellationToken) =>
        recorder.RecordAsync(
            new CtsOutcome(request.SubmissionId, request.Kind, [.. request.Rows().Values.Select(earTag => new CtsRowOutcome(earTag, status, causes))]),
            cancellationToken);

    [LoggerMessage(LogLevel.Information, "Stored the CTS {Kind} request {RequestId} for submission {SubmissionId}")]
    private partial void LogRequestStored(string kind, Guid submissionId, Guid requestId);

    [LoggerMessage(LogLevel.Information, "The CTS {Kind} request for submission {SubmissionId} is already {Status}")]
    private partial void LogAlreadySent(string kind, Guid submissionId, string status);

    [LoggerMessage(LogLevel.Information, "Sent the {Kind} of submission {SubmissionId} to CTS. Receipt: {ReceiptNumber}")]
    private partial void LogSent(string kind, Guid submissionId, long receiptNumber);

    [LoggerMessage(LogLevel.Warning, "CTS rejected the {Kind} of submission {SubmissionId}: {ErrorCode} {ErrorText}")]
    private partial void LogRejected(string kind, Guid submissionId, string? errorCode, string? errorText);

    [LoggerMessage(LogLevel.Error, "CTS already has the {Kind} of submission {SubmissionId} (TxnId {TxnId}), but its receipt was never stored: reconcile it by hand")]
    private partial void LogNeedsReconciliation(string kind, Guid submissionId, string txnId);
}
