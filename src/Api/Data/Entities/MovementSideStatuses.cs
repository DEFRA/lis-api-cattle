// <copyright file="MovementSideStatuses.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>The confirmation status of one side (off or on) of a movement (LREG-1061).</summary>
public static class MovementSideStatuses
{
    /// <summary>Inferred from the other side's report: this side's keeper has not reported it yet.</summary>
    public const string Expected = "expected";

    /// <summary>Reported by this side's own keeper. A keeper can only confirm their own side.</summary>
    public const string Confirmed = "confirmed";

    /// <summary>This side's keeper denies it.</summary>
    public const string Disputed = "disputed";

    /// <summary>Turned down; ignored when working out where the animal is.</summary>
    public const string Rejected = "rejected";
}
