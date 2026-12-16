// <copyright file="CtsStatuses.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// What CTS has said about something LIS recorded: an animal's birth, or one side of a movement. LIS is the primary
/// record, so this only tracks the copy CTS is fed until it is retired; it never changes LIS's own state.
/// </summary>
public static class CtsStatuses
{
    /// <summary>Recorded in LIS and waiting to be sent.</summary>
    public const string Pending = "pending";

    /// <summary>CTS accepted the request that carried it and returned a receipt; it has not validated it yet.</summary>
    public const string Sent = "sent";

    /// <summary>CTS validated and accepted it.</summary>
    public const string Accepted = "accepted";

    /// <summary>CTS validated and rejected it; it needs reconciling.</summary>
    public const string Rejected = "rejected";

    /// <summary>CTS did not accept the request that carried it, or its results can never be fetched; it needs reconciling.</summary>
    public const string Failed = "failed";

    /// <summary>Whether CTS has given its final answer, which a later <see cref="Sent"/> must not undo.</summary>
    /// <param name="status">The status.</param>
    /// <returns><see langword="true"/> for accepted, rejected and failed.</returns>
    public static bool IsFinal(string? status) => status is Accepted or Rejected or Failed;
}
