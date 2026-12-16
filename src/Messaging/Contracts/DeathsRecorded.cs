// <copyright file="DeathsRecorded.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging.Contracts;

/// <summary>
/// The deaths LIS recorded from one death bundle: animals moved off their holding to slaughter or the knackers yard.
/// A redelivered bundle publishes it again, so consumers treat <see cref="SubmissionId"/> as the idempotency key.
/// </summary>
public sealed record DeathsRecorded
{
    /// <summary>The message type written on the envelope. Versioned, so a changed shape gets a new type.</summary>
    public const string MessageType = "defra.livestock.cattle.deaths-recorded.v1";

    /// <summary>Gets the submission that recorded the deaths. It is the idempotency key.</summary>
    public required Guid SubmissionId { get; init; }

    /// <summary>Gets the holding the animals died on, or left for slaughter.</summary>
    public required string Cph { get; init; }

    /// <summary>Gets when LIS recorded the deaths.</summary>
    public required DateTimeOffset RecordedAt { get; init; }

    /// <summary>Gets the animals that died.</summary>
    public required IReadOnlyList<RecordedDeath> Deaths { get; init; }
}
