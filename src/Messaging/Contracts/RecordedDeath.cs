// <copyright file="RecordedDeath.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging.Contracts;

/// <summary>
/// One animal that died, as LIS recorded it.
/// </summary>
/// <param name="EarTag">The ear tag.</param>
/// <param name="DateOfDeath">The date it died.</param>
/// <param name="Cph">Where it died: the keeper's holding, an abattoir, a vet and so on.</param>
/// <param name="Reason">Why it died.</param>
public sealed record RecordedDeath(string EarTag, DateOnly DateOfDeath, string? Cph = null, string? Reason = null);
