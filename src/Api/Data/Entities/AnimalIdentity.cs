// <copyright file="AnimalIdentity.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// An ear tag an animal is, or was, known by (<c>cattle.animal_identity</c>), valid from one date to another. The
/// current identity has no <see cref="ValidTo"/>, and <see cref="Animal.EarTag"/> is a copy of its tag. A tag only
/// ever identifies one animal, so an animal is found by any of its tags. The tag is linked to the issued tag in
/// <c>eartag.eartag</c> when LIS issued it; a tag LIS did not issue (a foreign tag, say) has no link.
/// </summary>
public class AnimalIdentity
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AnimalIdentity"/> class, current from the given date.
    /// </summary>
    /// <param name="earTag">The ear tag in CTS form.</param>
    /// <param name="issuedTag">The issued tag it matches, or <see langword="null"/> when LIS did not issue it.</param>
    /// <param name="validFrom">The date the animal was first known by the tag.</param>
    /// <param name="createdAt">When the identity was recorded.</param>
    internal AnimalIdentity(string earTag, EarTag? issuedTag, DateOnly validFrom, DateTimeOffset createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(earTag);

        EarTag = earTag;
        IssuedTag = issuedTag;
        EarTagId = issuedTag?.Id;
        IdentityTypeId = IdentityType.IdFor(earTag, issued: issuedTag is not null);
        ValidFrom = validFrom;
        CreatedAt = createdAt;
    }

    // For EF Core materialisation.
    private AnimalIdentity()
    {
    }

    /// <summary>Gets the ID, assigned by the database when the identity is first saved.</summary>
    public long Id { get; }

    /// <summary>Gets the animal's ID, set by EF Core from the animal the identity belongs to.</summary>
    public long AnimalId { get; }

    /// <summary>Gets the kind of tag (see <see cref="IdentityType"/>).</summary>
    public short IdentityTypeId { get; private set; }

    /// <summary>Gets the ear tag in CTS form.</summary>
    public string EarTag { get; private set; } = string.Empty;

    /// <summary>Gets the ID of the issued tag in <c>eartag.eartag</c>, or <see langword="null"/> when LIS did not issue it.</summary>
    public long? EarTagId { get; private set; }

    /// <summary>Gets the issued tag, when it is loaded or the identity is new.</summary>
    public EarTag? IssuedTag { get; private set; }

    /// <summary>Gets the date the animal was first known by the tag.</summary>
    public DateOnly ValidFrom { get; private set; }

    /// <summary>Gets the date the animal stopped being known by the tag, or <see langword="null"/> while it is current.</summary>
    public DateOnly? ValidTo { get; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Gets a value indicating whether this is the animal's current tag.</summary>
    public bool IsCurrent => ValidTo is null;
}
