// <copyright file="CadsNotificationOptions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cads;

/// <summary>
/// The SQS queue of cattle events (births, deaths and moves) to tell CADS about. The queue is subscribed to the cattle
/// events topic; a notification CADS does not take is retried by SQS, then moves to the queue's dead-letter queue.
/// </summary>
public sealed class CadsNotificationOptions
{
    public const string SectionName = "CadsNotifications";

    /// <summary>Gets or sets the queue. When empty, CADS is not notified.</summary>
    public string QueueUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the queue's dead-letter queue. Only read by the detailed health check, which reports the queue as
    /// Degraded while it holds messages.
    /// </summary>
    public string DeadLetterQueueUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this instance reads the queue.</summary>
    public bool EnableConsumer { get; set; } = true;

    /// <summary>Gets or sets the most notifications sent at once.</summary>
    public int MaxNumberOfConcurrentMessages { get; set; } = 10;

    /// <summary>Gets or sets the long-poll wait, 0 to 20 seconds.</summary>
    public int WaitTimeSeconds { get; set; } = 20;

    /// <summary>Gets or sets how long a received notification is hidden from other instances. At least 6.</summary>
    public int VisibilityTimeoutSeconds { get; set; } = 60;
}
