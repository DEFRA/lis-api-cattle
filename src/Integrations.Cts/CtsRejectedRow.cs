// <copyright file="CtsRejectedRow.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

/// <summary>A row CTS rejected.</summary>
/// <param name="RowNum">The row number from the request.</param>
/// <param name="EarTag">The ear tag CTS echoed back, if any.</param>
/// <param name="Causes">Why CTS rejected the row.</param>
public sealed record CtsRejectedRow(int RowNum, string? EarTag, IReadOnlyList<CtsCause> Causes);
