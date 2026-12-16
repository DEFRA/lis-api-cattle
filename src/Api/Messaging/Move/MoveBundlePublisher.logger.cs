// <copyright file="MoveBundlePublisher.logger.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

public partial class MoveBundlePublisher
{
    [LoggerMessage(LogLevel.Information, "Enqueued move bundle {SubmissionId}. MessageId: {MessageId}")]
    partial void LogEnqueuedMoveBundle(Guid submissionId, string messageId);

    [LoggerMessage(LogLevel.Error, "Failed to enqueue move bundle {SubmissionId}")]
    partial void LogFailedToEnqueueMoveBundle(Guid submissionId, Exception exception);

    [LoggerMessage(LogLevel.Error, "Move bundle {SubmissionId} was not queued because AWS:Queues:Move:QueueUrl is not set")]
    partial void LogMoveBundleQueueIsNotConfigured(Guid submissionId);
}
