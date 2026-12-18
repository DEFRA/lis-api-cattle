// <copyright file="RelationshipType.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// How a calf is related to another animal (<c>cattle.relationship_type</c>): its genetic dam, surrogate dam or sire.
/// The ids are assigned explicitly in the changelog, so they match in every environment. Read-only: the rows come from
/// the changelog.
/// </summary>
public class RelationshipType
{
    /// <summary>The ID of the genetic dam: the calf's mother by blood.</summary>
    public const short GeneticDamId = 1;

    /// <summary>The ID of the surrogate dam: the cow that carried the calf, when it was not its genetic dam.</summary>
    public const short SurrogateDamId = 2;

    /// <summary>The ID of the sire.</summary>
    public const short SireId = 3;

    // For EF Core materialisation.
    protected RelationshipType()
    {
    }

    public short Id { get; }

    /// <summary>Gets the code: GENETIC_DAM, SURROGATE_DAM or SIRE.</summary>
    public string Code { get; } = string.Empty;

    /// <summary>Gets the description.</summary>
    public string Description { get; } = string.Empty;
}
