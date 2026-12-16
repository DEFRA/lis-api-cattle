// <copyright file="MoveBundleOutcome.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

/// <summary>
/// What happened to a queued move bundle once it was applied in LIS. LIS is the primary record, so none of these
/// undo the moves LIS accepted; they only say what CTS was told.
/// </summary>
public enum MoveBundleOutcome
{
    /// <summary>The bundle was applied to LIS, with at least one animal accepted.</summary>
    Applied,

    /// <summary>The bundle was applied to LIS, but LIS turned down every animal in it.</summary>
    AllRejected,

    /// <summary>The bundle was already applied (a redelivered message), so nothing was done.</summary>
    AlreadyApplied,
}
