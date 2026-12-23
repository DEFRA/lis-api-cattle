// <copyright file="LuisQueueOptions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

/// <summary>
/// The LUIS import queue (section <c>LuisQueue</c>): an SQS FIFO queue that carries the downloaded export, in the
/// order it was downloaded, to the importer.
/// </summary>
public sealed class LuisQueueOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "LuisQueue";

    /// <summary>
    /// Gets or sets the FIFO queue's URL (it ends in <c>.fifo</c>). Empty: nothing is downloaded, as it could not be
    /// queued.
    /// </summary>
    public string QueueUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the queue's dead-letter queue, read only by the detailed health check.</summary>
    public string DeadLetterQueueUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this instance reads the queue.</summary>
    public bool EnableConsumer { get; set; } = true;

    /// <summary>Gets or sets how long one receive waits for messages, in seconds.</summary>
    public int WaitTimeSeconds { get; set; } = 20;

    /// <summary>Gets or sets how long a received message is hidden from other instances, in seconds.</summary>
    public int VisibilityTimeoutSeconds { get; set; } = 300;

    /// <summary>
    /// Gets or sets the most tags in one message. A downloaded page with more is split into several messages, sent in
    /// order, so a message stays within the SQS size limit.
    /// </summary>
    public int MaxTagsPerMessage { get; set; } = 200;
}
