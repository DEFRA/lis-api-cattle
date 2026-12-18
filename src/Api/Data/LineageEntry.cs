// <copyright file="LineageEntry.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data;

using Defra.Livestock.Api.Data.Entities;

/// <summary>
/// One parent found by <see cref="AnimalLineage.TraceAncestryAsync"/>.
/// </summary>
internal sealed record LineageEntry
{
    /// <summary>Gets how many generations back the parent is: 1 for the animal's own parents.</summary>
    public int Generation { get; init; }

    /// <summary>Gets the ID of the calf whose parent this is: the traced animal, or one of its ancestors.</summary>
    public long AnimalId { get; init; }

    /// <summary>Gets how the parent is related to that calf (see <see cref="RelationshipType"/>).</summary>
    public short RelationshipTypeId { get; init; }

    /// <summary>Gets the parent's ear tag as the calf's registration declared it.</summary>
    public string? RelatedEarTag { get; init; }

    /// <summary>Gets the parent's record, or <see langword="null"/> when LIS holds no animal by the tag (the branch ends).</summary>
    public long? RelatedAnimalId { get; init; }

    /// <summary>Gets the parent's current ear tag, when its record is linked.</summary>
    public string? RelatedCurrentEarTag { get; init; }

    /// <summary>Gets the parent's name, as declared (a sire's name, say).</summary>
    public string? RelatedName { get; init; }
}
