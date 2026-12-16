// <copyright file="CadsDeltaPage.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cads.Delta;

/// <summary>
/// One page of the CADS delta of changes.
/// </summary>
/// <param name="Changes">The changes, oldest first.</param>
/// <param name="NextCursor">Where to resume from: store it once the changes are applied.</param>
/// <param name="HasMore">Whether another page is ready now.</param>
public sealed record CadsDeltaPage(IReadOnlyList<CadsChange> Changes, string NextCursor, bool HasMore);
