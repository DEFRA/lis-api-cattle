// <copyright file="CtsRowStatuses.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

/// <summary>
/// What CTS has said about one animal in a request. <see cref="Accepted"/>, <see cref="Rejected"/> and
/// <see cref="Failed"/> are final.
/// </summary>
public static class CtsRowStatuses
{
    /// <summary>CTS returned a receipt for the request; it has not validated the row yet.</summary>
    public const string Sent = "sent";

    /// <summary>CTS accepted the row.</summary>
    public const string Accepted = "accepted";

    /// <summary>CTS rejected the row, with its causes.</summary>
    public const string Rejected = "rejected";

    /// <summary>CTS rejected the whole request, or its results can never be fetched.</summary>
    public const string Failed = "failed";
}
