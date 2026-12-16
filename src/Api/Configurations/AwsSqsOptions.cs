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

    // How long a received message stays hidden from other instances. It must be longer than the worst-case
    // processing time (every CTS attempt, plus Postgres where the handler stores anything), or a second instance
    // could pick the message up too.
    public int VisibilityTimeoutSeconds { get; set; } = 300;

    // The queue's redrive maxReceiveCount. The worker logs an error on the last attempt before SQS moves the
    // message to the dead-letter queue.
    public int MaxReceiveCount { get; set; } = 5;
}
