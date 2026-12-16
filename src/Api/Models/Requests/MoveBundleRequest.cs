// <copyright file="MoveBundleRequest.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Models.Requests;

using System.ComponentModel;

/// <summary>
/// Represents the request payload for submitting a bundle of cattle moves on to or off one holding.
/// </summary>
public class MoveBundleRequest
{
    /// <summary>
    /// Gets or sets the client reference identifier for the move bundle.
    /// </summary>
    [Description("The client reference identifier for the move bundle.")]
    public required string ClientReference { get; set; }

    /// <summary>
    /// Gets or sets the holding the animals are moving on to or off.
    /// </summary>
    [Description("The holding the animals are moving on to or off.")]
    public required HoldingRequest Holding { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the user or system submitting the bundle.
    /// </summary>
    [Description("The identifier of the user or system submitting the bundle.")]
    public required string SubmittedBy { get; set; }

    /// <summary>
    /// Gets or sets the direction of every move in the bundle relative to the holding: 'on' or 'off'.
    /// </summary>
    [Description("The direction of every move in the bundle relative to the holding: 'on' or 'off'.")]
    public required string Direction { get; set; }

    /// <summary>
    /// Gets or sets why the animals are moving: 'move' (the default) or 'death'. A death bundle moves the animals
    /// off the holding to a slaughterhouse or knackers yard, and they are recorded as dead.
    /// </summary>
    [Description("Why the animals are moving: 'move' (the default) or 'death'. A death bundle must be an 'off' move, and the animals are recorded as dead.")]
    public string? Reason { get; set; }

    /// <summary>
    /// Gets or sets the list of animal moves included in the bundle.
    /// </summary>
    [Description("The list of animal moves included in the bundle.")]
    public List<AnimalMoveRequest> Animals { get; set; } = [];
}
