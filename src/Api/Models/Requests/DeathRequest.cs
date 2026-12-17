// <copyright file="DeathRequest.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Models.Requests;

using System.ComponentModel;

/// <summary>
/// Represents where, when and why an animal died.
/// </summary>
public class DeathRequest
{
    /// <summary>
    /// Gets or sets the CPH of the place the animal died: the keeper's holding, an abattoir, a vet and so on.
    /// </summary>
    [Description("The CPH of the place the animal died: the keeper's holding, an abattoir, a vet and so on.")]
    public required string Cph { get; set; }

    /// <summary>
    /// Gets or sets the date the animal died.
    /// </summary>
    [Description("The date the animal died.")]
    public required DateOnly DateOfDeath { get; set; }

    /// <summary>
    /// Gets or sets why the animal died.
    /// </summary>
    [Description("Why the animal died.")]
    public required string Reason { get; set; }
}
