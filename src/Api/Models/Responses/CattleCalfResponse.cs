// <copyright file="CattleCalfResponse.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Models.Responses;

using System.ComponentModel;

/// <summary>
/// A calf in a cow's calving history: just enough to list it. Its full details come from the cattle details endpoint
/// by its ear tag.
/// </summary>
public class CattleCalfResponse
{
    /// <summary>
    /// Gets or sets the calf's current ear tag.
    /// </summary>
    [Description("The calf's current ear tag.")]
    public string EarTag { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the calf's date of birth.
    /// </summary>
    [Description("The calf's date of birth.")]
    public DateOnly? DateBirth { get; set; }

    /// <summary>
    /// Gets or sets the calf's age in whole months: today, or at its death if it has died. Null when its date of
    /// birth is not known.
    /// </summary>
    [Description("The calf's age in whole months: today, or at its death if it has died. Null when its date of birth is not known.")]
    public int? AgeInMonths { get; set; }

    /// <summary>
    /// Gets or sets whether the calf is alive: Alive or Dead.
    /// </summary>
    [Description("Whether the calf is alive: Alive or Dead.")]
    public string State { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the date the calf died. Null while it is alive.
    /// </summary>
    [Description("The date the calf died. Null while it is alive.")]
    public DateOnly? DateDeath { get; set; }

    /// <summary>
    /// Gets or sets the calf's sex.
    /// </summary>
    [Description("The calf's sex.")]
    public string? Sex { get; set; }

    /// <summary>
    /// Gets or sets the state of the calf's record: Unknown, New, Processing, Active or Suspended.
    /// </summary>
    [Description("The state of the calf's record: Unknown, New, Processing, Active or Suspended.")]
    public string? Status { get; set; }

    /// <summary>
    /// Gets or sets how the cow is the calf's dam: genetic, or surrogate (she carried a calf that is not hers).
    /// </summary>
    [Description("How the cow is the calf's dam: genetic, or surrogate (she carried a calf that is not hers).")]
    public string DamType { get; set; } = string.Empty;
}
