// <copyright file="LuisExportResponse.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis.Export;

using System.Text.Json.Serialization;

/// <summary>
/// One page of the LUIS ear tag export (<c>GET Hsa/{v}/Export</c>). Reading a page consumes it: LUIS does not serve it
/// again unless asked to reissue it.
/// </summary>
public sealed record LuisExportResponse
{
    /// <summary>Gets the tag records: one per ear, so a tag number usually appears twice.</summary>
    [JsonPropertyName("Tags")]
    public IReadOnlyList<LuisExportRecord>? Tags { get; init; }

    /// <summary>Gets the number of records LUIS says the page holds.</summary>
    [JsonPropertyName("Records")]
    public int Records { get; init; }

    /// <summary>Gets a value indicating whether there is more to download.</summary>
    [JsonPropertyName("Further")]
    public bool Further { get; init; }
}
