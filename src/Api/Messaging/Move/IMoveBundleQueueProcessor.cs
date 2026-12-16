// <copyright file="IMoveBundleQueueProcessor.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

/// <summary>
/// Reads one batch of move bundles from the queue.
/// </summary>
public interface IMoveBundleQueueProcessor
{
    /// <summary>
    /// Receives and handles one batch of messages.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number of messages handled and deleted.</returns>
    Task<int> ProcessMessagesAsync(CancellationToken cancellationToken = default);
}
