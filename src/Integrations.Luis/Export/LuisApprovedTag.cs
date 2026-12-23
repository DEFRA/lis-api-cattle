// <copyright file="LuisApprovedTag.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis.Export;

using System.Text.Json.Serialization;

/// <summary>The approved tag (tag specification) of an export record.</summary>
public sealed record LuisApprovedTag
{
    [JsonPropertyName("Approved_Tag_Id")]
    public int ApprovedTagId { get; init; }

    [JsonPropertyName("Tag_Name")]
    public string? TagName { get; init; }

    [JsonPropertyName("Tag_EID")]
    public bool TagEid { get; init; }

    [JsonPropertyName("Tag_Primary")]
    public bool TagPrimary { get; init; }

    [JsonPropertyName("Tag_Slaughter")]
    public bool TagSlaughter { get; init; }

    [JsonPropertyName("Legacy_Code")]
    public string? LegacyCode { get; init; }

    [JsonPropertyName("Manufacturers_Code")]
    public string? ManufacturersCode { get; init; }

    [JsonPropertyName("Tag_Class_Name")]
    public string? TagClassName { get; init; }
}
