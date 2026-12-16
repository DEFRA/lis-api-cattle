// <copyright file="AwsSqsOptions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Configurations;

/// <summary>
/// The settings for one bundle queue, held under <c>AWS:Queues:{name}</c> (see <see cref="SqsQueueNames"/>).
/// </summary>
public class AwsSqsOptions
{
    // The queue's URL. Each bundle queue must be its own queue: each consumer expects a different message.
    public string QueueUrl { get; set; } = string.Empty;

    // The queue's dead-letter queue. Optional, and only read by GET /health/detailed: the redrive policy on the
    // queue itself decides where failed messages go. Any message on it reports the queue as Degraded.
    public string DeadLetterQueueUrl { get; set; } = string.Empty;

    // Whether this instance reads the queue. AWS:EnableBackgroundConsumer must also be true.
    public bool EnableConsumer { get; set; } = true;

    // How long a received message stays hidden from other instances. The message bus extends it while the handler
    // runs, so it only needs to outlast the bus's extension threshold (at least 6 seconds; less is raised to that).
    public int VisibilityTimeoutSeconds { get; set; } = 300;
}
