// <copyright file="Sex.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// An animal's sex (<c>cattle.sex</c>). The ids are assigned explicitly in the changelog, so they match in every
/// environment. Read-only: the rows come from the changelog.
/// </summary>
public class Sex
{
    /// <summary>The ID of the sex when it is not known.</summary>
    public const short UnknownId = 0;

    /// <summary>The ID of male.</summary>
    public const short MaleId = 1;

    /// <summary>The ID of female.</summary>
    public const short FemaleId = 2;

    // For EF Core materialisation.
    protected Sex()
    {
    }

    public short Id { get; }

    /// <summary>Gets the description: Unknown, Male or Female.</summary>
    public string Description { get; } = string.Empty;

    /// <summary>
    /// Finds the sex a bundle gave (m, f, male or female, in any case).
    /// </summary>
    /// <param name="sex">The sex as received.</param>
    /// <returns>Its ID, or <see langword="null"/> when the value is not recognised.</returns>
    public static short? IdFor(string? sex) => sex?.Trim().ToUpperInvariant() switch
    {
        "M" or "MALE" => MaleId,
        "F" or "FEMALE" => FemaleId,
        "U" or "UNKNOWN" => UnknownId,
        _ => null,
    };

    /// <summary>Gets the description of a sex ID, for responses and events.</summary>
    /// <param name="id">The sex ID.</param>
    /// <returns>Unknown, Male or Female.</returns>
    public static string DescriptionOf(short id) => id switch
    {
        MaleId => "Male",
        FemaleId => "Female",
        _ => "Unknown",
    };
}
