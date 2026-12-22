// <copyright file="LuisExportRecord.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis.Export;

using System.Text.Json.Serialization;

/// <summary>
/// One record of the LUIS export: one physical tag (ear) of a tag number. Only the fields LIS uses are read. The
/// keeper's name, address and phone numbers (<c>KeeperDetails</c>) are deliberately left out, so they are never held,
/// queued or logged.
/// </summary>
public sealed record LuisExportRecord
{
    [JsonPropertyName("Export_Id")]
    public int ExportId { get; init; }

    /// <summary>Gets what happened to the tag: <c>New</c>, <c>Cancelled</c> or <c>Replacement</c>.</summary>
    [JsonPropertyName("Status")]
    public string? Status { get; init; }

    [JsonPropertyName("Country")]
    public string? Country { get; init; }

    [JsonPropertyName("CPH")]
    public string? Cph { get; init; }

    [JsonPropertyName("Herd")]
    public string? Herd { get; init; }

    /// <summary>Gets which ear the record is for: 1 or 2.</summary>
    [JsonPropertyName("For_Tag")]
    public int ForTag { get; init; }

    /// <summary>Gets how many times this ear's tag has been reprinted, in all.</summary>
    [JsonPropertyName("Tag_Replica_Count")]
    public int TagReplicaCount { get; init; }

    [JsonPropertyName("Order_Type_Id")]
    public string? OrderType { get; init; }

    /// <summary>Gets when the tag was ordered, in UK local time and without an offset (<c>2026-08-28T15:03:02.65</c>).</summary>
    [JsonPropertyName("Order_Date")]
    public string? OrderDate { get; init; }

    [JsonPropertyName("Defra_Ref")]
    public string? DefraRef { get; init; }

    [JsonPropertyName("Colour")]
    public string? Colour { get; init; }

    [JsonPropertyName("Tag")]
    public LuisTag? Tag { get; init; }

    [JsonPropertyName("Manufacturer")]
    public LuisManufacturer? Manufacturer { get; init; }

    [JsonPropertyName("Approved_Tag")]
    public LuisApprovedTag? ApprovedTag { get; init; }
}
