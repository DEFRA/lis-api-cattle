// <copyright file="HealthService.logger.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Services;

using Microsoft.Extensions.Logging;

public partial class HealthService
{
    [LoggerMessage(LogLevel.Warning, "Database health check timed out after {Timeout}")]
    partial void LogDatabaseHealthCheckTimedOut(TimeSpan timeout, Exception exception);

    [LoggerMessage(LogLevel.Error, "Database health check failed")]
    partial void LogDatabaseHealthCheckFailed(Exception exception);

    [LoggerMessage(LogLevel.Warning, "Queue health check for {QueueUrl} timed out after {Timeout}")]
    partial void LogQueueHealthCheckTimedOut(string queueUrl, TimeSpan timeout, Exception exception);

    [LoggerMessage(LogLevel.Error, "Queue health check failed for SQS queue {QueueUrl}")]
    partial void LogQueueHealthCheckFailed(string queueUrl, Exception exception);

    [LoggerMessage(LogLevel.Warning, "Dead-letter queue {DeadLetterQueueUrl} holds {MessageCount} message(s)")]
    partial void LogDeadLetterQueueHasMessages(string deadLetterQueueUrl, int messageCount);

    [LoggerMessage(LogLevel.Warning, "Quartz health check timed out after {Timeout}")]
    partial void LogQuartzHealthCheckTimedOut(TimeSpan timeout, Exception exception);

    [LoggerMessage(LogLevel.Error, "Quartz health check failed")]
    partial void LogQuartzHealthCheckFailed(Exception exception);
}
