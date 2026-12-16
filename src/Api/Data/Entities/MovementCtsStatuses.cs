// <copyright file="MovementCtsStatuses.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// Whether CTS has been told about one side of a movement. LIS is the primary record, so this only tracks the copy
/// CTS is fed until it is retired; it never changes where LIS says the animal is.
/// </summary>
public static class MovementCtsStatuses
{
    /// <summary>Stored in LIS and waiting to be sent.</summary>
    public const string Pending = "pending";

    /// <summary>CTS accepted the request that carried it and returned a receipt.</summary>
    public const string Sent = "sent";

    /// <summary>CTS did not accept the request that carried it; it needs reconciling.</summary>
    public const string Failed = "failed";
}
