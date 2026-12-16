// <copyright file="CtsRowOutcome.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

/// <summary>
/// What CTS has said about one animal.
/// </summary>
/// <param name="EarTag">The ear tag, in the form it was sent to CTS.</param>
/// <param name="Status">See <see cref="CtsRowStatuses"/>.</param>
/// <param name="Causes">Why CTS rejected the animal or failed the request; empty otherwise.</param>
public sealed record CtsRowOutcome(string EarTag, string Status, IReadOnlyList<CtsCause> Causes);
