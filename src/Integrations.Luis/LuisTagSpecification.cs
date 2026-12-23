// <copyright file="LuisTagSpecification.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

/// <summary>The approved tag (tag specification) of a tag, as LUIS identifies it.</summary>
/// <param name="ExternalId">The LUIS <c>Approved_Tag_Id</c>.</param>
/// <param name="Name">The tag's name, for example <c>Ultra Junior Visual</c>.</param>
/// <param name="IsEid">Whether it is an electronic (EID) tag.</param>
/// <param name="IsPrimary">Whether it is a primary tag.</param>
/// <param name="IsSlaughter">Whether it is a slaughter tag.</param>
/// <param name="LegacyCode">The legacy code, for example <c>050_0</c>.</param>
/// <param name="ManufacturerCode">The manufacturer's own code for it.</param>
/// <param name="TagClass">The class, for example <c>Flag</c> or <c>Button</c>.</param>
public sealed record LuisTagSpecification(
    string ExternalId,
    string? Name,
    bool IsEid,
    bool IsPrimary,
    bool IsSlaughter,
    string? LegacyCode,
    string? ManufacturerCode,
    string? TagClass);
