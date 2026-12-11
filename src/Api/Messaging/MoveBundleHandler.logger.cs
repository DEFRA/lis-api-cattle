// <copyright file="MoveBundleHandler.logger.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Lis.Api.Messaging;

public partial class MoveBundleHandler
{
    [LoggerMessage(LogLevel.Information, "Sent move bundle {SubmissionId} (client reference {ClientReference}, {AnimalCount} animals) to CTS. Receipt number: {ReceiptNumber}")]
    partial void LogMoveBundleSentToCts(Guid submissionId, string clientReference, long receiptNumber, int animalCount);

    [LoggerMessage(LogLevel.Warning, "CTS reports move bundle {SubmissionId} (TxnId {TxnId}) as already submitted, so it is not sent again. The receipt was logged when it was first sent")]
    partial void LogMoveBundleAlreadySubmitted(Guid submissionId, string txnId);

    [LoggerMessage(LogLevel.Error, "CTS rejected move bundle {SubmissionId} (client reference {ClientReference}): {ErrorCode}: {ErrorText}")]
    partial void LogMoveBundleRejectedByCts(Guid submissionId, string clientReference, string? errorCode, string? errorText);
}
