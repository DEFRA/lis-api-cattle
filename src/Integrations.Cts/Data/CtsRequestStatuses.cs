// <copyright file="CtsRequestStatuses.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts.Data;

/// <summary>Where a CTS request is (<c>cts.requests.status</c>).</summary>
public static class CtsRequestStatuses
{
    /// <summary>Stored, not yet accepted by CTS.</summary>
    public const string Pending = "pending";

    /// <summary>CTS returned a receipt; its validation results are being fetched.</summary>
    public const string Sent = "sent";

    /// <summary>CTS returned a result for every row.</summary>
    public const string Complete = "complete";

    /// <summary>CTS rejected the request, or its results can never be fetched.</summary>
    public const string Failed = "failed";
}
