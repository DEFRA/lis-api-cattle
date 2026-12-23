// <copyright file="AnimalLineage.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data;

using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// Calves and their parents (<c>cattle.animal_relationship</c>): links a calf to its parents' records, finds the
/// calves of a dam or sire, and traces an animal's ancestry back through the generations. Parents are found by ear tag
/// through <see cref="AnimalFinder"/>, so by any tag they are, or were, known by.
/// </summary>
internal static class AnimalLineage
{
    /// <summary>The most generations <see cref="TraceAncestryAsync"/> goes back unless told otherwise.</summary>
    public const int DefaultGenerations = 10;

    private static readonly short[] Dams = [RelationshipType.GeneticDamId];
    private static readonly short[] DamsAndSurrogates = [RelationshipType.GeneticDamId, RelationshipType.SurrogateDamId];
    private static readonly short[] Sires = [RelationshipType.SireId];
    private static readonly short[] Bloodline = [RelationshipType.GeneticDamId, RelationshipType.SireId];
    private static readonly short[] AllParents = [RelationshipType.GeneticDamId, RelationshipType.SurrogateDamId, RelationshipType.SireId];

    /// <summary>
    /// Links new animals into the family tree, in the caller's unit of work: each new animal's declared parents are
    /// linked to their records, and the calves already recorded against a new animal's tag, waiting for it, are linked
    /// to it. A parent registered in the same unit of work is linked too. A parent LIS holds no animal for stays
    /// unlinked, with its tag kept, until that animal is registered.
    /// </summary>
    /// <param name="dbContext">The context that will save the new animals; the parents are loaded into it, tracked.</param>
    /// <param name="newAnimals">The animals being registered, added or about to be added to the context.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public static async Task LinkParentsAsync(DbContext dbContext, IReadOnlyCollection<Animal> newAnimals, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(newAnimals);

        // The new animals by every tag they are known by: a calf's parent may be registered alongside it.
        var newByTag = new Dictionary<string, Animal>(StringComparer.Ordinal);
        foreach (var animal in newAnimals)
        {
            foreach (var identity in animal.Identities)
            {
                newByTag.TryAdd(identity.EarTag, animal);
            }
        }

        var declared = newAnimals
            .SelectMany(a => a.Relationships.Select(r => (Calf: a, Relationship: r)))
            .Where(x => x.Relationship.RelatedEarTag is not null && !x.Relationship.IsLinked)
            .ToList();

        // Tracked, so linking to them does not insert them again.
        var existing = await dbContext.Set<Animal>()
            .FindByEarTagsAsync(declared.Select(x => x.Relationship.RelatedEarTag!).Where(t => !newByTag.ContainsKey(t)), cancellationToken);

        foreach (var (calf, relationship) in declared)
        {
            var tag = relationship.RelatedEarTag!;
            var parent = newByTag.GetValueOrDefault(tag) ?? existing.GetValueOrDefault(tag);

            // An animal declared as its own parent is left unlinked: it would loop the family tree.
            if (parent is not null && !ReferenceEquals(parent, calf))
            {
                relationship.LinkTo(parent);
            }
        }

        // Calves recorded before their parent was registered.
        var newTags = newByTag.Keys.ToList();
        var waiting = await dbContext.Set<AnimalRelationship>()
            .Where(r => r.RelatedAnimalId == null && r.RelatedEarTag != null && newTags.Contains(r.RelatedEarTag))
            .ToListAsync(cancellationToken);

        foreach (var relationship in waiting)
        {
            relationship.LinkTo(newByTag[relationship.RelatedEarTag!]);
        }
    }

    /// <summary>
    /// Finds the calves of a dam, by any ear tag she is, or was, known by. When LIS holds no animal by the tag, the
    /// calves that declared it are found.
    /// </summary>
    /// <param name="animals">The query to search (the caller chooses tracking and includes).</param>
    /// <param name="damEarTag">The dam's ear tag, as entered.</param>
    /// <param name="includeSurrogate">Whether to include the calves she carried as a surrogate dam.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The calves, oldest first.</returns>
    public static Task<List<Animal>> FindCalvesOfDamAsync(
        this IQueryable<Animal> animals,
        string damEarTag,
        bool includeSurrogate = false,
        CancellationToken cancellationToken = default) =>
        animals.FindCalvesAsync(damEarTag, includeSurrogate ? DamsAndSurrogates : Dams, cancellationToken);

    /// <summary>
    /// Finds the calves of a dam LIS already holds: those linked to her record, and any declaring one of her tags that
    /// are not linked yet. Saves looking her up again when the caller has her.
    /// </summary>
    /// <param name="animals">The query to search (the caller chooses tracking and includes).</param>
    /// <param name="dam">The dam, with her identities loaded (as <see cref="AnimalFinder"/> loads them).</param>
    /// <param name="includeSurrogate">Whether to include the calves she carried as a surrogate dam.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The calves, oldest first.</returns>
    public static Task<List<Animal>> FindCalvesOfDamAsync(
        this IQueryable<Animal> animals,
        Animal dam,
        bool includeSurrogate = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(animals);
        ArgumentNullException.ThrowIfNull(dam);
        return animals.CalvesOf(dam, includeSurrogate ? DamsAndSurrogates : Dams).ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Finds the calves of a sire, by any ear tag he is, or was, known by. When LIS holds no animal by the tag, the
    /// calves that declared it are found.
    /// </summary>
    /// <param name="animals">The query to search (the caller chooses tracking and includes).</param>
    /// <param name="sireEarTag">The sire's ear tag, as entered.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The calves, oldest first.</returns>
    public static Task<List<Animal>> FindCalvesOfSireAsync(
        this IQueryable<Animal> animals,
        string sireEarTag,
        CancellationToken cancellationToken = default) =>
        animals.FindCalvesAsync(sireEarTag, Sires, cancellationToken);

    /// <summary>
    /// Traces an animal's ancestry back through the generations: its parents, their parents, and so on. A parent LIS
    /// holds no animal for ends its branch, with the tag or name that was declared. An ancestor reached twice through
    /// different branches (in-breeding) appears on each; a loop in the records (an animal recorded as its own
    /// ancestor) is cut where it repeats.
    /// </summary>
    /// <param name="dbContext">The context to read from.</param>
    /// <param name="earTag">The animal's ear tag, as entered: any tag it is, or was, known by.</param>
    /// <param name="generations">The most generations to go back; 1 is the parents alone.</param>
    /// <param name="includeSurrogates">Whether to include surrogate dams, who are not of the bloodline.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// One entry per parent found, nearest generation first, or <see langword="null"/> when LIS holds no animal by
    /// the tag.
    /// </returns>
    public static async Task<List<LineageEntry>?> TraceAncestryAsync(
        this DbContext dbContext,
        string earTag,
        int generations = DefaultGenerations,
        bool includeSurrogates = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentOutOfRangeException.ThrowIfLessThan(generations, 1);

        var animal = await dbContext.Set<Animal>().AsNoTracking().FindByEarTagAsync(earTag, cancellationToken);
        if (animal is null)
        {
            return null;
        }

        var types = includeSurrogates ? AllParents : Bloodline;

        // Each step goes from a calf to its parents' rows. The CYCLE clause stops a branch at an animal already on it.
        return await dbContext.Database
            .SqlQuery<LineageEntry>($"""
                WITH RECURSIVE lineage AS (
                    SELECT r.animal_id, r.relationship_type_id, r.related_ear_tag, r.related_animal_id, r.related_name,
                           1 AS generation
                    FROM cattle.animal_relationship r
                    WHERE r.animal_id = {animal.Id} AND r.relationship_type_id = ANY({types})
                    UNION ALL
                    SELECT r.animal_id, r.relationship_type_id, r.related_ear_tag, r.related_animal_id, r.related_name,
                           l.generation + 1
                    FROM lineage l
                    JOIN cattle.animal_relationship r ON r.animal_id = l.related_animal_id
                    WHERE l.generation < {generations} AND r.relationship_type_id = ANY({types})
                ) CYCLE animal_id SET is_cycle USING path
                SELECT l.generation AS "Generation",
                       l.animal_id AS "AnimalId",
                       l.relationship_type_id AS "RelationshipTypeId",
                       l.related_ear_tag AS "RelatedEarTag",
                       l.related_animal_id AS "RelatedAnimalId",
                       p.ear_tag AS "RelatedCurrentEarTag",
                       l.related_name AS "RelatedName"
                FROM lineage l
                LEFT JOIN cattle.animal p ON p.id = l.related_animal_id
                WHERE NOT l.is_cycle
                ORDER BY l.generation, l.animal_id, l.relationship_type_id
                """)
            .ToListAsync(cancellationToken);
    }

    private static async Task<List<Animal>> FindCalvesAsync(
        this IQueryable<Animal> animals,
        string parentEarTag,
        short[] types,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(animals);

        if (CtsFormat.EarTag(parentEarTag) is not { } tag)
        {
            return [];
        }

        var parent = await animals.AsNoTracking().FindByEarTagAsync(tag, cancellationToken);

        if (parent is not null)
        {
            return await animals.CalvesOf(parent, types).ToListAsync(cancellationToken);
        }

        // LIS holds no animal by the tag: the calves that declared it.
        return await animals
            .Where(a => a.Relationships.Any(r => types.Contains(r.RelationshipTypeId) && r.RelatedEarTag == tag))
            .OrderBy(a => a.DateBirth)
            .ThenBy(a => a.Id)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// The calves linked to the parent's record, and any declaring one of its tags that is not linked yet, oldest first.
    /// </summary>
    private static IOrderedQueryable<Animal> CalvesOf(this IQueryable<Animal> animals, Animal parent, short[] types)
    {
        var parentId = parent.Id;
        var parentTags = parent.Identities.Select(i => i.EarTag).ToList();
        return animals
            .Where(a => a.Relationships.Any(r => types.Contains(r.RelationshipTypeId)
                && (r.RelatedAnimalId == parentId
                    || (r.RelatedAnimalId == null && r.RelatedEarTag != null && parentTags.Contains(r.RelatedEarTag)))))
            .OrderBy(a => a.DateBirth)
            .ThenBy(a => a.Id);
    }
}
