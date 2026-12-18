// <copyright file="AnimalFinder.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data;

using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// Finds animals by ear tag, through <c>cattle.animal_identity</c>: an animal is found by any tag it is, or was,
/// known by, not only by the current copy on <see cref="Animal.EarTag"/>. This is how the API finds an animal.
/// </summary>
/// <remarks>
/// Each method is called on the caller's query, so the caller chooses tracking, includes and filters
/// (<c>dbContext.Set&lt;Animal&gt;().AsNoTracking().Include(a =&gt; a.Breed)</c>, say). The animals' identities are
/// always loaded. Ear tags are compared in CTS form (see <see cref="CtsFormat.EarTag"/>), so they may be given as
/// entered.
/// </remarks>
internal static class AnimalFinder
{
    /// <summary>
    /// Filters the animals to those known by any of the ear tags.
    /// </summary>
    /// <param name="animals">The query to filter.</param>
    /// <param name="earTags">The ear tags, in CTS form.</param>
    /// <returns>The filtered query.</returns>
    public static IQueryable<Animal> KnownBy(this IQueryable<Animal> animals, IReadOnlyCollection<string> earTags)
    {
        ArgumentNullException.ThrowIfNull(animals);
        ArgumentNullException.ThrowIfNull(earTags);

        return animals.Where(a => a.Identities.Any(i => earTags.Contains(i.EarTag)));
    }

    /// <summary>
    /// Finds the animal known by an ear tag.
    /// </summary>
    /// <param name="animals">The query to search.</param>
    /// <param name="earTag">The ear tag, as entered.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The animal, or <see langword="null"/> when no animal is known by the tag.</returns>
    public static async Task<Animal?> FindByEarTagAsync(
        this IQueryable<Animal> animals,
        string? earTag,
        CancellationToken cancellationToken = default)
    {
        if (CtsFormat.EarTag(earTag) is not { } tag)
        {
            return null;
        }

        var found = await animals.FindByEarTagsAsync([tag], cancellationToken);
        return found.GetValueOrDefault(tag);
    }

    /// <summary>
    /// Finds the animals known by any of the ear tags.
    /// </summary>
    /// <param name="animals">The query to search.</param>
    /// <param name="earTags">The ear tags, as entered.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// Each ear tag that names an animal, in CTS form, with its animal. Two tags of the same animal (an old one and
    /// the current one) both name it.
    /// </returns>
    public static async Task<Dictionary<string, Animal>> FindByEarTagsAsync(
        this IQueryable<Animal> animals,
        IEnumerable<string> earTags,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(animals);
        ArgumentNullException.ThrowIfNull(earTags);

        var tags = earTags
            .Select(CtsFormat.EarTag)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        var byEarTag = new Dictionary<string, Animal>(StringComparer.Ordinal);
        if (tags.Count == 0)
        {
            return byEarTag;
        }

        var list = tags.ToList();
        var found = await animals
            .Include(a => a.Identities)
            .KnownBy(list)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        foreach (var animal in found)
        {
            foreach (var identity in animal.Identities.Where(i => tags.Contains(i.EarTag)))
            {
                byEarTag[identity.EarTag] = animal;
            }
        }

        return byEarTag;
    }
}
