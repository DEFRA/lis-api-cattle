// <copyright file="MoveBundleOutcome.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Lis.Api.Messaging;

/// <summary>
/// What happened to a queued move bundle.
/// </summary>
public enum MoveBundleOutcome
{
    /// <summary>The bundle was sent to CTS, which returned a receipt.</summary>
    Sent,

    /// <summary>CTS rejected the bundle outright. Sending it again would not help.</summary>
    Rejected,

    /// <summary>CTS already had the bundle's transaction (a redelivered message), so nothing more was done.</summary>
    AlreadySubmitted,
}
