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
    /// <summary>The accepted moves were sent to CTS, which returned a receipt.</summary>
    Sent,

    /// <summary>CTS rejected the request outright. The moves stand in LIS; their CTS state is failed.</summary>
    Rejected,

    /// <summary>CTS already had the bundle's transaction, but its receipt was never stored: it needs reconciling.</summary>
    AlreadySubmitted,

    /// <summary>A redelivered message for a bundle that already has its CTS outcome: nothing more was done.</summary>
    AlreadyHandled,

    /// <summary>LIS turned down every animal in the bundle, so there was nothing to send to CTS.</summary>
    NothingToSend,
}
