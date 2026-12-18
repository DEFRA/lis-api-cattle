// <copyright file="CtsResultsFetcher.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

using Defra.Livestock.Integrations.Cts.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Asks CTS for the validation results of a request it has a receipt for, records what CTS returned on LIS's
/// records, and asks again later until CTS has returned a result for every row.
/// </summary>
/// <remarks>
/// Results that are not ready, CTS being unavailable and other CTS errors send another delayed message. A receipt CTS
/// does not recognise (<c>CTWS002</c>) is asked about again until <see cref="CtsQueueOptions.UnknownReceiptMaxAgeHours"/>
/// after the request was sent, then the request fails. Repeating a fetch records the same outcome again, which
/// changes nothing.
/// </remarks>
public sealed partial class CtsResultsFetcher(
    CtsDbContext dbContext,
    ICtsWebClient cts,
    ICtsQueue queue,
    ICtsOutcomeRecorder recorder,
    TimeProvider timeProvider,
    IOptions<CtsQueueOptions> options,
    ILogger<CtsResultsFetcher> logger)
{
    /// <summary>Fetches the request's results.</summary>
    /// <param name="message">The message.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the results are recorded, or the next fetch is queued.</returns>
    public async Task FetchAsync(FetchCtsResults message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        dbContext.ChangeTracker.Clear();
        var request = await dbContext.Requests.SingleOrDefaultAsync(r => r.Id == message.RequestId, cancellationToken);
        if (request is null)
        {
            LogRequestNotFound(message.RequestId, message.SubmissionId);
            return;
        }

        if (request.Status != CtsRequestStatuses.Sent || request.ReceiptNumber is not { } receiptNumber)
        {
            // A repeated message for a request that already has its outcome.
            return;
        }

        var results = await cts.GetResultsAsync(request.Kind, receiptNumber, cancellationToken);
        var now = timeProvider.GetUtcNow();
        request.RecordPoll(now);

        switch (results.State)
        {
            case CtsValidationResultsState.NotReady:
                LogNotReady(request.Kind, request.SubmissionId, receiptNumber);
                await SaveAndFetchLaterAsync(request, cancellationToken);
                return;

            case CtsValidationResultsState.Failed:
                await HandleFailureAsync(request, receiptNumber, results, now, cancellationToken);
                return;
        }

        if (!string.IsNullOrEmpty(results.TxnId) && results.TxnId != request.TxnId)
        {
            LogResultsForAnotherTransaction(request.Kind, request.SubmissionId, receiptNumber);
            await SaveAndFetchLaterAsync(request, cancellationToken);
            return;
        }

        var rows = request.Rows();
        var outcomes = Outcomes(request, rows, results);
        if (outcomes.Count > 0)
        {
            await recorder.RecordAsync(new CtsOutcome(request.SubmissionId, request.Kind, outcomes), cancellationToken);
        }

        var answered = results.AcceptedRows.Concat(results.RejectedRows.Select(r => r.RowNum)).ToHashSet();
        if (rows.Keys.All(answered.Contains))
        {
            request.MarkComplete(now);
            await dbContext.SaveChangesAsync(cancellationToken);
            LogComplete(request.Kind, request.SubmissionId, results.AcceptedRows.Count, results.RejectedRows.Count);
            return;
        }

        LogPartlyAnswered(request.Kind, request.SubmissionId, answered.Count, rows.Count);
        await SaveAndFetchLaterAsync(request, cancellationToken);
    }

    private List<CtsRowOutcome> Outcomes(CtsRequest request, IReadOnlyDictionary<int, string> rows, CtsValidationResults results)
    {
        var outcomes = new List<CtsRowOutcome>();
        foreach (var rowNum in results.AcceptedRows)
        {
            if (EarTagOf(rowNum, null) is { } earTag)
            {
                outcomes.Add(new CtsRowOutcome(earTag, CtsRowStatuses.Accepted, []));
            }
        }

        foreach (var rejected in results.RejectedRows)
        {
            if (EarTagOf(rejected.RowNum, rejected.EarTag) is { } earTag)
            {
                outcomes.Add(new CtsRowOutcome(earTag, CtsRowStatuses.Rejected, rejected.Causes));
            }
        }

        return outcomes;

        string? EarTagOf(int rowNum, string? echoedEarTag)
        {
            if (rows.TryGetValue(rowNum, out var earTag)
                && (echoedEarTag is null || string.Equals(echoedEarTag, earTag, StringComparison.Ordinal)))
            {
                return earTag;
            }

            // Leave the animal as it is rather than record an outcome against the wrong one.
            LogRowNotMatched(request.Kind, request.SubmissionId, rowNum);
            return null;
        }
    }

    private async Task HandleFailureAsync(CtsRequest request, long receiptNumber, CtsValidationResults results, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var maxAge = TimeSpan.FromHours(Math.Max(0, options.Value.UnknownReceiptMaxAgeHours));
        if (results.ErrorCode == CtsValidationResults.ReceiptNotFoundExNum && now - (request.SentAt ?? request.CreatedAt) >= maxAge)
        {
            // CTS still does not know the receipt long after it issued it, so the results can never be fetched.
            var errorText = results.ErrorText ?? "CTS does not recognise the receipt.";
            var cause = new CtsCause(results.ErrorCode, errorText, null, null);
            await recorder.RecordAsync(
                new CtsOutcome(request.SubmissionId, request.Kind, [.. request.Rows().Values.Select(earTag => new CtsRowOutcome(earTag, CtsRowStatuses.Failed, [cause]))]),
                cancellationToken);
            request.MarkFailed(results.ErrorCode, errorText, now);
            await dbContext.SaveChangesAsync(cancellationToken);
            LogReceiptUnknown(request.Kind, request.SubmissionId, receiptNumber);
            return;
        }

        // CTS is unavailable or answered with an error: ask again later.
        LogResultsFailed(request.Kind, request.SubmissionId, receiptNumber, results.ErrorCode, results.ErrorText, results.IsTransient);
        await SaveAndFetchLaterAsync(request, cancellationToken);
    }

    private async Task SaveAndFetchLaterAsync(CtsRequest request, CancellationToken cancellationToken)
    {
        await dbContext.SaveChangesAsync(cancellationToken);
        await queue.FetchResultsLaterAsync(new FetchCtsResults { RequestId = request.Id, SubmissionId = request.SubmissionId }, cancellationToken);
    }

    [LoggerMessage(LogLevel.Warning, "CTS request {RequestId} for submission {SubmissionId} was not found, so its results were not fetched")]
    private partial void LogRequestNotFound(long requestId, Guid submissionId);

    [LoggerMessage(LogLevel.Information, "CTS has not finished validating the {Kind} of submission {SubmissionId} (receipt {ReceiptNumber})")]
    private partial void LogNotReady(string kind, Guid submissionId, long receiptNumber);

    [LoggerMessage(LogLevel.Warning, "CTS returned results for another transaction for the {Kind} of submission {SubmissionId} (receipt {ReceiptNumber})")]
    private partial void LogResultsForAnotherTransaction(string kind, Guid submissionId, long receiptNumber);

    [LoggerMessage(LogLevel.Information, "CTS has validated the {Kind} of submission {SubmissionId}: {Accepted} accepted, {Rejected} rejected")]
    private partial void LogComplete(string kind, Guid submissionId, int accepted, int rejected);

    [LoggerMessage(LogLevel.Information, "CTS has validated {Answered} of the {Rows} {Kind} of submission {SubmissionId}")]
    private partial void LogPartlyAnswered(string kind, Guid submissionId, int answered, int rows);

    [LoggerMessage(LogLevel.Warning, "CTS returned row {RowNum} for the {Kind} of submission {SubmissionId}, which matches no animal that was sent")]
    private partial void LogRowNotMatched(string kind, Guid submissionId, int rowNum);

    [LoggerMessage(LogLevel.Error, "CTS does not recognise receipt {ReceiptNumber} for the {Kind} of submission {SubmissionId}, so the request has failed")]
    private partial void LogReceiptUnknown(string kind, Guid submissionId, long receiptNumber);

    [LoggerMessage(LogLevel.Warning, "Fetching the CTS results for the {Kind} of submission {SubmissionId} (receipt {ReceiptNumber}) failed with {ErrorCode}: {ErrorText} (transient: {IsTransient})")]
    private partial void LogResultsFailed(string kind, Guid submissionId, long receiptNumber, string? errorCode, string? errorText, bool isTransient);
}
