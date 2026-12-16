// <copyright file="ICadsClient.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cads;

using Defra.Livestock.Messaging.Contracts;

/// <summary>
/// Tells CADS about the births, deaths and moves LIS recorded. Each call posts one bundle's worth, with its submission
/// ID as the idempotency key, as a notification may be sent more than once. A failure throws, so the notification is
/// retried.
/// </summary>
public interface ICadsClient
{
    /// <summary>Posts the births to CADS.</summary>
    /// <param name="births">The births LIS recorded.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>A task that completes once CADS has accepted them.</returns>
    Task NotifyBirthsAsync(BirthsRecorded births, CancellationToken cancellationToken = default);

    /// <summary>Posts the moves to CADS.</summary>
    /// <param name="moves">The moves LIS recorded.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>A task that completes once CADS has accepted them.</returns>
    Task NotifyMovesAsync(MovesRecorded moves, CancellationToken cancellationToken = default);

    /// <summary>Posts the deaths to CADS.</summary>
    /// <param name="deaths">The deaths LIS recorded.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>A task that completes once CADS has accepted them.</returns>
    Task NotifyDeathsAsync(DeathsRecorded deaths, CancellationToken cancellationToken = default);
}
