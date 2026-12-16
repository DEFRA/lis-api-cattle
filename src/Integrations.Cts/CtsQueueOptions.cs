// <copyright file="CtsQueueOptions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

/// <summary>
/// The CTS queue (section <c>CtsQueue</c>): what to send to CTS, and when to ask CTS for results.
/// </summary>
public sealed class CtsQueueOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "CtsQueue";

    /// <summary>Gets or sets the queue's URL. Empty: nothing is sent to CTS.</summary>
    public string QueueUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the queue's dead-letter queue, read only by the detailed health check.</summary>
    public string DeadLetterQueueUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this instance reads the queue.</summary>
    public bool EnableConsumer { get; set; } = true;

    /// <summary>Gets or sets how many messages one instance handles at once.</summary>
    public int MaxNumberOfConcurrentMessages { get; set; } = 10;

    /// <summary>Gets or sets how long one receive waits for messages, in seconds.</summary>
    public int WaitTimeSeconds { get; set; } = 20;

    /// <summary>Gets or sets how long a received message is hidden from other instances, in seconds.</summary>
    public int VisibilityTimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// Gets or sets how long to wait before asking CTS for a request's results, and between asks while they are not
    /// all in, in seconds. SQS allows at most 900.
    /// </summary>
    public int ResultsPollDelaySeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets how long after sending a request CTS may say it does not know the receipt (<c>CTWS002</c>)
    /// before the request is failed, in hours.
    /// </summary>
    public int UnknownReceiptMaxAgeHours { get; set; } = 24;
}
