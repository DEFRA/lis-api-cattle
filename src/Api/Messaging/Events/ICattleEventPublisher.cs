// <copyright file="ICattleEventPublisher.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Events;

/// <summary>
/// Publishes the births, deaths and moves a submission recorded in LIS to the cattle events topic.
/// </summary>
/// <remarks>
/// Each event is built from what LIS stored for the submission, so publishing again for a redelivered bundle sends
/// the same facts. Consumers treat the submission ID as the idempotency key.
/// </remarks>
public interface ICattleEventPublisher
{
    /// <summary>
    /// Publishes the births a registration bundle recorded.
    /// </summary>
    /// <param name="submissionId">The registration bundle's public reference (<c>intake.submission.reference</c>).</param>
    /// <param name="cancellationToken">A token to cancel the publish.</param>
    /// <returns>A task that completes once the event is published, or there was nothing to publish.</returns>
    /// <exception cref="Exception">The event could not be published. The bundle's message should be retried.</exception>
    Task PublishBirthsAsync(Guid submissionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes the moves and deaths a bundle recorded: a move bundle's moves or deaths, or the deaths of animals a
    /// registration bundle registered after they died. Birth journeys are published by <see cref="PublishBirthsAsync"/>.
    /// </summary>
    /// <param name="submissionId">The move or registration bundle's public reference (<c>intake.submission.reference</c>).</param>
    /// <param name="cancellationToken">A token to cancel the publish.</param>
    /// <returns>A task that completes once the event is published, or there was nothing to publish.</returns>
    /// <exception cref="Exception">The event could not be published. The bundle's message should be retried.</exception>
    Task PublishMovementsAsync(Guid submissionId, CancellationToken cancellationToken = default);
}
