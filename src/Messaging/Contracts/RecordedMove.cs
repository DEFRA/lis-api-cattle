// <copyright file="RecordedMove.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging.Contracts;

/// <summary>
/// One animal moved, as LIS recorded it.
/// </summary>
/// <param name="EarTag">The ear tag.</param>
/// <param name="DateOfMove">The date of the move.</param>
public sealed record RecordedMove(string EarTag, DateOnly DateOfMove);
