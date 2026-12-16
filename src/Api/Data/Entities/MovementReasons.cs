// <copyright file="MovementReasons.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>Why an animal made a journey (LREG-1061).</summary>
public static class MovementReasons
{
    /// <summary>The animal was born on the holding: the journey has only an on side.</summary>
    public const string Birth = "birth";

    /// <summary>An ordinary move between holdings.</summary>
    public const string Move = "move";

    /// <summary>Off the owner's holding on to a slaughterhouse or knackers yard. The animal is dead once the off is reported.</summary>
    public const string Death = "death";

    /// <summary>Loaded from the data held before LIS.</summary>
    public const string Migrated = "migrated";
}
