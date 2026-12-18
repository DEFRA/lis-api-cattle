// <copyright file="IdentityType.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// The kind of ear tag an animal is known by (<c>cattle.identity_type</c>): a UK tag, or a foreign one an imported
/// animal arrived with. The ids are assigned explicitly in the changelog, so they match in every environment.
/// Read-only: the rows come from the changelog.
/// </summary>
public class IdentityType
{
    /// <summary>The ID of a UK ear tag.</summary>
    public const short UkId = 1;

    /// <summary>The ID of a foreign ear tag.</summary>
    public const short ForeignId = 2;

    private const string UkPrefix = "UK";

    // For EF Core materialisation.
    protected IdentityType()
    {
    }

    public short Id { get; }

    /// <summary>Gets the code: UK or FOREIGN.</summary>
    public string Code { get; } = string.Empty;

    /// <summary>Gets the description.</summary>
    public string Description { get; } = string.Empty;

    /// <summary>
    /// Finds the kind of an ear tag: UK when LIS issued it or it starts with UK, otherwise foreign.
    /// </summary>
    /// <param name="earTag">The ear tag in CTS form.</param>
    /// <param name="issued">Whether the tag is on the issued list in <c>eartag.eartag</c>.</param>
    /// <returns>The identity type's ID.</returns>
    public static short IdFor(string earTag, bool issued) =>
        issued || earTag.StartsWith(UkPrefix, StringComparison.Ordinal) ? UkId : ForeignId;
}
