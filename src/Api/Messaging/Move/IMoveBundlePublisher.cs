// <copyright file="IMoveBundlePublisher.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

/// <summary>
/// Puts accepted move bundles on the move bundle queue.
/// </summary>
public interface IMoveBundlePublisher
{
    /// <summary>
    /// Sends the bundle to the queue.
    /// </summary>
    /// <param name="message">The bundle message.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes once SQS has accepted the message.</returns>
    /// <exception cref="Exceptions.ServiceUnavailableException">SQS is not configured or could not take the message.</exception>
    Task PublishAsync(MoveBundleMessage message, CancellationToken cancellationToken = default);
}
