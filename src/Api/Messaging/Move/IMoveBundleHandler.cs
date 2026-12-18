// <copyright file="IMoveBundleHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

/// <summary>
/// Applies a queued move bundle to LIS.
/// </summary>
public interface IMoveBundleHandler
{
    /// <summary>
    /// Handles one queued bundle. Safe to call more than once for the same message.
    /// </summary>
    /// <param name="message">The queued bundle.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The outcome. Once this returns, the message can be deleted.</returns>
    /// <exception cref="Exception">The bundle could not be applied. The message should be retried.</exception>
    Task<MoveBundleOutcome> HandleAsync(MoveBundleMessage message, CancellationToken cancellationToken = default);
}
