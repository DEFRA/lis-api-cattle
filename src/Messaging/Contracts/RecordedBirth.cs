// <copyright file="RecordedBirth.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging.Contracts;

/// <summary>
/// One animal born, as LIS recorded it.
/// </summary>
/// <param name="EarTag">The ear tag.</param>
/// <param name="DateOfBirth">The date of birth.</param>
/// <param name="Sex">The sex.</param>
/// <param name="Breed">The breed code.</param>
/// <param name="GeneticDamEarTag">The genetic dam's ear tag.</param>
/// <param name="SurrogateDamEarTag">The surrogate dam's ear tag, when there is one.</param>
/// <param name="SireEarTag">The sire's ear tag, when known.</param>
public sealed record RecordedBirth(
    string EarTag,
    DateOnly? DateOfBirth,
    string? Sex,
    string? Breed,
    string? GeneticDamEarTag,
    string? SurrogateDamEarTag,
    string? SireEarTag);
