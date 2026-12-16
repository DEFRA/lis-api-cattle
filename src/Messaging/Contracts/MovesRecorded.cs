// <copyright file="MovesRecorded.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging.Contracts;

/// <summary>
/// The moves LIS recorded from one move bundle: animals moved on to, or off, one holding. A death is published as
/// <see cref="DeathsRecorded"/> instead. A redelivered bundle publishes it again, so consumers treat
/// <see cref="SubmissionId"/> as the idempotency key.
/// </summary>
public sealed record MovesRecorded
{
    /// <summary>The message type written on the envelope. Versioned, so a changed shape gets a new type.</summary>
    public const string MessageType = "defra.livestock.cattle.moves-recorded.v1";

    /// <summary>The direction of animals arriving at the holding.</summary>
    public const string On = "on";

    /// <summary>The direction of animals leaving the holding.</summary>
    public const string Off = "off";

    /// <summary>Gets the submission that recorded the moves. It is the idempotency key.</summary>
    public required Guid SubmissionId { get; init; }

    /// <summary>Gets the holding that reported the moves.</summary>
    public required string Cph { get; init; }

    /// <summary>Gets the direction, <see cref="On"/> or <see cref="Off"/>, relative to <see cref="Cph"/>.</summary>
    public required string Direction { get; init; }

    /// <summary>Gets when LIS recorded the moves.</summary>
    public required DateTimeOffset RecordedAt { get; init; }

    /// <summary>Gets the animals moved.</summary>
    public required IReadOnlyList<RecordedMove> Moves { get; init; }
}
