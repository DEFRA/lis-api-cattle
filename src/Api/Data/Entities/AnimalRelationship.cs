// <copyright file="AnimalRelationship.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// One of a calf's parents (<c>cattle.animal_relationship</c>): its genetic dam, surrogate dam or sire (see
/// <see cref="RelationshipType"/>). The parent's ear tag is kept as declared, and the parent's animal record is linked
/// once LIS holds an animal by that tag. A sire may be given by name alone, and is then never linked.
/// </summary>
public class AnimalRelationship
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AnimalRelationship"/> class, not yet linked to the parent's record.
    /// </summary>
    /// <param name="relationshipTypeId">How the parent is related to the calf (see <see cref="RelationshipType"/>).</param>
    /// <param name="relatedEarTag">The parent's ear tag in CTS form, or <see langword="null"/> when only a name was given.</param>
    /// <param name="relatedName">The parent's name, as declared (a sire's name, say).</param>
    /// <param name="createdAt">When the relationship was recorded.</param>
    internal AnimalRelationship(short relationshipTypeId, string? relatedEarTag, string? relatedName, DateTimeOffset createdAt)
    {
        if (string.IsNullOrWhiteSpace(relatedEarTag) && string.IsNullOrWhiteSpace(relatedName))
        {
            throw new ArgumentException("A relationship needs the parent's ear tag or name.", nameof(relatedEarTag));
        }

        RelationshipTypeId = relationshipTypeId;
        RelatedEarTag = string.IsNullOrWhiteSpace(relatedEarTag) ? null : relatedEarTag;
        RelatedName = string.IsNullOrWhiteSpace(relatedName) ? null : relatedName.Trim();
        CreatedAt = createdAt;
    }

    // For EF Core materialisation.
    private AnimalRelationship()
    {
    }

    /// <summary>Gets the ID, assigned by the database when the relationship is first saved.</summary>
    public long Id { get; }

    /// <summary>Gets the calf's ID, set by EF Core from the animal the relationship belongs to.</summary>
    public long AnimalId { get; }

    /// <summary>Gets how the parent is related to the calf (see <see cref="RelationshipType"/>).</summary>
    public short RelationshipTypeId { get; private set; }

    /// <summary>Gets the parent's ear tag in CTS form, as declared, or <see langword="null"/> when only a name was given.</summary>
    public string? RelatedEarTag { get; private set; }

    /// <summary>Gets the parent's animal record, or <see langword="null"/> while LIS holds no animal by its tag.</summary>
    public long? RelatedAnimalId { get; private set; }

    /// <summary>Gets the parent's animal record, when it is loaded or was linked in this unit of work.</summary>
    public Animal? RelatedAnimal { get; private set; }

    /// <summary>Gets the parent's name, as declared.</summary>
    public string? RelatedName { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Gets a value indicating whether the parent's animal record is linked.</summary>
    public bool IsLinked => RelatedAnimalId is not null || RelatedAnimal is not null;

    /// <summary>
    /// Links the parent's animal record. The parent must be tracked by the context that saves the relationship (or be
    /// new in it), so that saving does not try to insert it again.
    /// </summary>
    /// <param name="parent">The parent's animal record.</param>
    internal void LinkTo(Animal parent)
    {
        ArgumentNullException.ThrowIfNull(parent);

        RelatedAnimal = parent;
        if (parent.Id != 0)
        {
            RelatedAnimalId = parent.Id;
        }
    }
}
