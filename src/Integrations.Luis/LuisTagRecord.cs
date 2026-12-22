// <copyright file="LuisTagRecord.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

/// <summary>
/// One export record as the importer takes it: one physical tag (ear) of a tag number, with only what LIS keeps.
/// </summary>
public sealed record LuisTagRecord
{
    /// <summary>Gets the tag number as printed, for example <c>UK240001304599</c>.</summary>
    public string? Tag { get; init; }

    /// <summary>Gets which ear the record is for: 1 or 2.</summary>
    public int ForTag { get; init; }

    /// <summary>Gets what happened to the tag, as LUIS sent it: <c>New</c>, <c>Cancelled</c> or <c>Replacement</c>.</summary>
    public string? Status { get; init; }

    public string? Cph { get; init; }

    public string? Herd { get; init; }

    public string? Country { get; init; }

    public string? Colour { get; init; }

    /// <summary>Gets the order type as LUIS sent it, for example <c>Conventional</c>.</summary>
    public string? OrderType { get; init; }

    /// <summary>Gets when the tag was ordered, with the UK offset LUIS leaves out.</summary>
    public DateTimeOffset? OrderDate { get; init; }

    public string? DefraRef { get; init; }

    /// <summary>Gets how many times this ear's tag has been reprinted, in all.</summary>
    public int ReplicaCount { get; init; }

    public LuisTagManufacturer? Manufacturer { get; init; }

    public LuisTagSpecification? Specification { get; init; }
}
