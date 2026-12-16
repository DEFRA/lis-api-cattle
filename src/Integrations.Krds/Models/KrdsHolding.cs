// <copyright file="KrdsHolding.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Krds.Models;

/// <summary>
/// The holding detail returned by the keeper-data-api V2 holdings endpoint.
/// </summary>
public sealed record KrdsHolding(
    string? Identifier,
    string? HoldingType,
    string? Name,
    DateTimeOffset? StartDate,
    DateTimeOffset? EndDate,
    KrdsLocation? Location,
    IReadOnlyList<KrdsAssociation>? Associations,
    IReadOnlyList<string>? AllowedSpecies,
    IReadOnlyList<KrdsMark>? Marks);
