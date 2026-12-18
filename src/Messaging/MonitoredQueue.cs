// <copyright file="MonitoredQueue.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging;

/// <summary>
/// A queue a module consumes, for the detailed health check: reported as <c>queue:{Name}</c>, and Degraded while its
/// dead-letter queue holds messages.
/// </summary>
/// <param name="Name">The name the queue is reported under, in lower case.</param>
/// <param name="QueueUrl">The queue.</param>
/// <param name="DeadLetterQueueUrl">The queue's dead-letter queue, or empty when it is not known.</param>
public sealed record MonitoredQueue(string Name, string QueueUrl, string DeadLetterQueueUrl);
