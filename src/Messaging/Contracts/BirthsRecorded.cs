// <copyright file="BirthsRecorded.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging.Contracts;

/// <summary>
/// The births LIS recorded from one registration bundle. Published to the cattle events topic once the animals are
/// stored; a redelivered bundle publishes it again, so consumers treat <see cref="SubmissionId"/> as the idempotency key.
/// </summary>
public sealed record BirthsRecorded
{
    /// <summary>The message type written on the envelope. Versioned, so a changed shape gets a new type.</summary>
    public const string MessageType = "defra.livestock.cattle.births-recorded.v1";

    /// <summary>Gets the submission that recorded the births. It is the idempotency key.</summary>
    public required Guid SubmissionId { get; init; }

    /// <summary>Gets the holding the animals were born on.</summary>
    public required string Cph { get; init; }

    /// <summary>Gets when LIS recorded the births.</summary>
    public required DateTimeOffset RecordedAt { get; init; }

    /// <summary>Gets the animals born.</summary>
    public required IReadOnlyList<RecordedBirth> Births { get; init; }
}
