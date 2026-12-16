// <copyright file="KrdsHoldingSearch.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Krds.Models;

/// <summary>
/// The query parameters of the keeper-data-api V2 holdings search. Each is sent only when set.
/// </summary>
public sealed record KrdsHoldingSearch(
    string? Search = null,
    int? Page = null,
    int? PageSize = null,
    string? Sort = null,
    string? Order = null);
