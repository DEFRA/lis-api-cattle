// <copyright file="ICtsQueue.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

/// <summary>
/// Puts messages on the CTS queue.
/// </summary>
public interface ICtsQueue
{
    /// <summary>Gets a value indicating whether the CTS queue is configured.</summary>
    bool IsConfigured { get; }

    /// <summary>Asks for what LIS recorded to be sent to CTS.</summary>
    /// <param name="message">The message.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the message is on the queue.</returns>
    Task SubmitAsync(SubmitToCts message, CancellationToken cancellationToken);

    /// <summary>Asks for a request's results to be fetched after <see cref="CtsQueueOptions.ResultsPollDelaySeconds"/>.</summary>
    /// <param name="message">The message.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the message is on the queue.</returns>
    Task FetchResultsLaterAsync(FetchCtsResults message, CancellationToken cancellationToken);
}
