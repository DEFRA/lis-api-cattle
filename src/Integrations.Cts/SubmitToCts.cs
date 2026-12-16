// <copyright file="SubmitToCts.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

using Defra.Livestock.Messaging.Contracts;

/// <summary>
/// A message on the CTS queue: send what LIS recorded for one submission to CTS. It carries exactly one of the
/// cattle events, named by <see cref="Kind"/>.
/// </summary>
public sealed record SubmitToCts
{
    /// <summary>The message type identifier on the bus.</summary>
    public const string MessageType = "defra.livestock.cattle.cts.submit.v1";

    /// <summary>Gets what is sent (see <see cref="CtsRequestKinds"/>).</summary>
    public required string Kind { get; init; }

    /// <summary>Gets the births, when <see cref="Kind"/> is births.</summary>
    public BirthsRecorded? Births { get; init; }

    /// <summary>Gets the moves, when <see cref="Kind"/> is moves.</summary>
    public MovesRecorded? Moves { get; init; }

    /// <summary>Gets the deaths, when <see cref="Kind"/> is deaths.</summary>
    public DeathsRecorded? Deaths { get; init; }

    /// <summary>Gets the LIS submission the event is for.</summary>
    public Guid SubmissionId => Births?.SubmissionId ?? Moves?.SubmissionId ?? Deaths?.SubmissionId ?? Guid.Empty;
}
