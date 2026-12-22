// <copyright file="LuisManufacturer.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis.Export;

using System.Text.Json.Serialization;

/// <summary>The manufacturer of an export record's tag.</summary>
public sealed record LuisManufacturer
{
    [JsonPropertyName("Manufacturer_Id")]
    public int ManufacturerId { get; init; }

    [JsonPropertyName("Manufacturer_Name")]
    public string? ManufacturerName { get; init; }
}
