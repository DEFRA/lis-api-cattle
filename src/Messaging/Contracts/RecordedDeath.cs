// <copyright file="RecordedDeath.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging.Contracts;

/// <summary>
/// One animal that died, as LIS recorded it.
/// </summary>
/// <param name="EarTag">The ear tag.</param>
/// <param name="DateOfDeath">The date of death: the date it moved off the holding.</param>
public sealed record RecordedDeath(string EarTag, DateOnly DateOfDeath);
