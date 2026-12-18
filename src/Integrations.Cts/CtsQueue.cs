// <copyright file="CtsQueue.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

using AWS.Messaging.Publishers.SQS;
using Microsoft.Extensions.Options;

/// <summary>
/// Puts messages on the CTS queue through the shared message bus.
/// </summary>
public sealed class CtsQueue(ISQSPublisher publisher, IOptions<CtsQueueOptions> options) : ICtsQueue
{
    // The longest delay SQS allows.
    private const int MaxDelaySeconds = 900;

    /// <inheritdoc />
    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.QueueUrl);

    /// <inheritdoc />
    public Task SubmitAsync(SubmitToCts message, CancellationToken cancellationToken) =>
        publisher.SendAsync(message, null, cancellationToken);

    /// <inheritdoc />
    public Task FetchResultsLaterAsync(FetchCtsResults message, CancellationToken cancellationToken) =>
        publisher.SendAsync(
            message,
            new SQSOptions { DelaySeconds = Math.Clamp(options.Value.ResultsPollDelaySeconds, 0, MaxDelaySeconds) },
            cancellationToken);
}
