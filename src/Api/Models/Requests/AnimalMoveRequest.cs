// <copyright file="AnimalMoveRequest.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Models.Requests;

using System.ComponentModel;

/// <summary>
/// Represents the move of one animal within a cattle move bundle.
/// </summary>
public class AnimalMoveRequest
{
    /// <summary>
    /// Gets or sets the ear tag of the animal being moved.
    /// </summary>
    [Description("The ear tag of the animal being moved.")]
    public required string EarTag { get; set; }

    /// <summary>
    /// Gets or sets the date the animal moved.
    /// </summary>
    [Description("The date the animal moved.")]
    public required DateOnly DateOfMove { get; set; }

    /// <summary>
    /// Gets or sets where, when and why the animal died. Required in a 'death' bundle, and not allowed in any other.
    /// </summary>
    [Description("Where, when and why the animal died. Required in a 'death' bundle, and not allowed in any other.")]
    public DeathRequest? Death { get; set; }
}
