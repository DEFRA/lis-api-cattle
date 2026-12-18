// <copyright file="MessageBusBuilderExtensions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging;

using AWS.Messaging.Configuration;

/// <summary>
/// The one way every queue is consumed, so the API and each integration poll their queues alike.
/// </summary>
public static class MessageBusBuilderExtensions
{
    /// <summary>
    /// Polls <paramref name="queueUrl"/>. Add a handler for each message type the queue carries as well.
    /// </summary>
    /// <param name="bus">The message bus builder.</param>
    /// <param name="queueUrl">The queue to poll.</param>
    /// <param name="options">How to poll it.</param>
    /// <returns>The message bus builder.</returns>
    public static IMessageBusBuilder AddSqsConsumer(this IMessageBusBuilder bus, string queueUrl, SqsConsumerOptions options)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentException.ThrowIfNullOrWhiteSpace(queueUrl);
        ArgumentNullException.ThrowIfNull(options);

        return bus.AddSQSPoller(queueUrl, poller =>
        {
            poller.MaxNumberOfConcurrentMessages = options.MaxNumberOfConcurrentMessages > 0 ? options.MaxNumberOfConcurrentMessages : 10;
            poller.WaitTimeSeconds = options.WaitTimeSeconds is >= 0 and <= 20 ? options.WaitTimeSeconds : 20;

            // The bus extends the visibility timeout while the handler runs, once it is within the extension
            // threshold of expiring, so the timeout must be longer than that threshold.
            poller.VisibilityTimeout = Math.Max(poller.VisibilityTimeoutExtensionThreshold + 1, options.VisibilityTimeoutSeconds);
        });
    }
}
