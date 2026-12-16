// <copyright file="ICattleEventSubscriber.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging;

using Defra.Livestock.Messaging.Contracts;

/// <summary>
/// An integration in the same process that takes each cattle event as the API publishes it, alongside the cattle
/// events topic.
/// </summary>
/// <remarks>
/// AWS.Messaging routes a message to a handler by its type alone, whichever queue it came from, so two integrations
/// in one process cannot both subscribe a queue to the topic and handle the same event. An integration that is not
/// the topic's only in-process consumer takes the event here instead, and puts its own message on its own queue, so
/// it still retries on its own. Each call must be safe to repeat: the API calls it on every delivery of the bundle,
/// and retries the bundle when it throws.
/// </remarks>
public interface ICattleEventSubscriber
{
    /// <summary>Takes the births LIS recorded for a registration.</summary>
    /// <param name="births">The births.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the event has been taken.</returns>
    Task OnBirthsRecordedAsync(BirthsRecorded births, CancellationToken cancellationToken);

    /// <summary>Takes the moves LIS recorded for a move bundle.</summary>
    /// <param name="moves">The moves.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the event has been taken.</returns>
    Task OnMovesRecordedAsync(MovesRecorded moves, CancellationToken cancellationToken);

    /// <summary>Takes the deaths LIS recorded for a move bundle.</summary>
    /// <param name="deaths">The deaths.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the event has been taken.</returns>
    Task OnDeathsRecordedAsync(DeathsRecorded deaths, CancellationToken cancellationToken);
}
