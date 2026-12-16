// <copyright file="MoveBundleHandler.logger.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

using Defra.Livestock.Api.Data.Entities;

public partial class MoveBundleHandler
{
    [LoggerMessage(LogLevel.Information, "Applied move bundle {SubmissionId} (client reference {ClientReference}) to LIS: {AcceptedCount} animals accepted, {RejectedCount} rejected, {DiedCount} recorded as dead")]
    partial void LogBundleApplied(Guid submissionId, string clientReference, int acceptedCount, int rejectedCount, int diedCount);

    [LoggerMessage(LogLevel.Information, "Move bundle {SubmissionId} was already applied, so it is not applied again")]
    partial void LogBundleAlreadyApplied(Guid submissionId);

    [LoggerMessage(LogLevel.Warning, "Ear tag {EarTag} of an animal recorded as dead is {Status}, not used, so it was left as it is")]
    partial void LogEarTagNotMadeDead(string earTag, EarTagStatus status);

    [LoggerMessage(LogLevel.Information, "LIS rejected every animal in move bundle {SubmissionId}, so nothing was sent to CTS")]
    partial void LogNothingToSend(Guid submissionId);

    [LoggerMessage(LogLevel.Information, "Move bundle {SubmissionId} already has its CTS outcome (status {Status}), so it is not sent again")]
    partial void LogBundleAlreadyHasCtsOutcome(Guid submissionId, string status);

    [LoggerMessage(LogLevel.Information, "Sent move bundle {SubmissionId} (client reference {ClientReference}, {MovementCount} journey sides) to CTS. Receipt number: {ReceiptNumber}")]
    partial void LogMoveBundleSentToCts(Guid submissionId, string clientReference, long receiptNumber, int movementCount);

    [LoggerMessage(LogLevel.Error, "CTS reports move bundle {SubmissionId} (TxnId {TxnId}) as already submitted, but its receipt was never stored. The bundle needs reconciling with CTS")]
    partial void LogMoveBundleNeedsReconciliation(Guid submissionId, string txnId);

    [LoggerMessage(LogLevel.Error, "CTS rejected move bundle {SubmissionId} (client reference {ClientReference}): {ErrorCode}: {ErrorText}. The moves stand in LIS")]
    partial void LogMoveBundleRejectedByCts(Guid submissionId, string clientReference, string? errorCode, string? errorText);
}
