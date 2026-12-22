// <copyright file="LuisTagManufacturer.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

/// <summary>The manufacturer of a tag, as LUIS identifies it.</summary>
/// <param name="ExternalId">The LUIS <c>Manufacturer_Id</c>.</param>
/// <param name="Name">The manufacturer's name.</param>
public sealed record LuisTagManufacturer(string ExternalId, string? Name);
