// <copyright file="MoveBundleQueueProcessor.logger.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

public partial class MoveBundleQueueProcessor
{
    [LoggerMessage(LogLevel.Warning, "AWS:Queues:Move:QueueUrl is not set, so no move bundles are read")]
    partial void LogMoveBundleQueueUrlIsNotConfigured();

    [LoggerMessage(LogLevel.Error, "Failed to receive move bundles from SQS")]
    partial void LogFailedToReceiveMoveBundles(Exception exception);

    [LoggerMessage(LogLevel.Information, "Processed move bundle {SubmissionId}: {Outcome}")]
    partial void LogMoveBundleProcessed(Guid submissionId, MoveBundleOutcome outcome);

    [LoggerMessage(LogLevel.Error, "SQS message {MessageId} is not a readable move bundle (receive count {ReceiveCount}). It is left to go to the dead-letter queue")]
    partial void LogUnreadableMoveBundleMessage(string messageId, int receiveCount);

    [LoggerMessage(LogLevel.Warning, "Move bundle {SubmissionId} (SQS message {MessageId}) failed on receive {ReceiveCount} and will be retried")]
    partial void LogMoveBundleWillBeRetried(Guid? submissionId, string messageId, int receiveCount, Exception exception);

    [LoggerMessage(LogLevel.Error, "Move bundle {SubmissionId} (SQS message {MessageId}) failed on receive {ReceiveCount}, its last attempt, and goes to the dead-letter queue")]
    partial void LogMoveBundleGoingToDeadLetterQueue(Guid? submissionId, string messageId, int receiveCount, Exception exception);
}
