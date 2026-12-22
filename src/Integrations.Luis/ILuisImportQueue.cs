// <copyright file="ILuisImportQueue.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

/// <summary>
/// Puts downloaded export pages on the LUIS import FIFO queue.
/// </summary>
public interface ILuisImportQueue
{
    /// <summary>Gets a value indicating whether the queue is configured.</summary>
    bool IsConfigured { get; }

    /// <summary>Queues a message, after every message queued before it.</summary>
    /// <param name="message">The message.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the message is on the queue.</returns>
    Task SendAsync(ImportLuisTags message, CancellationToken cancellationToken);
}
