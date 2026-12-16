// <copyright file="CadsChange.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cads.Delta;

using System.Text.Json;

/// <summary>
/// One change in the CADS delta. Until the CADS contract is agreed, the change itself is kept as CADS sent it.
/// </summary>
/// <param name="Id">The CADS identifier of the change.</param>
/// <param name="Kind">What changed, as CADS names it.</param>
/// <param name="EarTag">The animal the change is about, when it is about one.</param>
/// <param name="ChangedAt">When the change happened in CADS.</param>
/// <param name="Data">The change as CADS sent it.</param>
public sealed record CadsChange(string Id, string Kind, string? EarTag, DateTimeOffset ChangedAt, JsonElement Data);
