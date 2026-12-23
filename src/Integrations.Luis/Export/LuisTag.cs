// <copyright file="LuisTag.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis.Export;

using System.Text.Json.Serialization;

/// <summary>The tag number of an export record.</summary>
public sealed record LuisTag
{
    /// <summary>Gets the tag number as printed, for example <c>UK240001304599</c>.</summary>
    [JsonPropertyName("Printed_Tag")]
    public string? PrintedTag { get; init; }
}
