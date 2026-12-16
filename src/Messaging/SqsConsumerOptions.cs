// <copyright file="SqsConsumerOptions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging;

/// <summary>
/// How one SQS queue is polled by the message bus.
/// </summary>
public sealed class SqsConsumerOptions
{
    /// <summary>Gets or sets the most messages handled at once. Values below 1 mean 10.</summary>
    public int MaxNumberOfConcurrentMessages { get; set; } = 10;

    /// <summary>Gets or sets the long-poll wait, 0 to 20 seconds. Other values mean 20.</summary>
    public int WaitTimeSeconds { get; set; } = 20;

    /// <summary>
    /// Gets or sets how long a received message is hidden from other instances. The bus extends it while the handler
    /// runs, so it only needs to outlast the bus's extension threshold; anything shorter is raised above it.
    /// </summary>
    public int VisibilityTimeoutSeconds { get; set; } = 300;
}
