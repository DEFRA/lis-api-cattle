// <copyright file="AnimalStatus.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// The state of an animal record (<c>cattle.animal_status</c>). The ids are assigned explicitly in the changelog, so
/// they match in every environment. Read-only: the rows come from the changelog.
/// </summary>
/// <remarks>
/// A record goes only <see cref="NewId"/> → <see cref="ProcessingId"/> → <see cref="ActiveId"/>, then
/// <see cref="ActiveId"/> → <see cref="SuspendedId"/> and back, as often as needed (see <see cref="Animal"/>). Death
/// is not a status: an animal with a date of death is dead, whatever its status.
/// </remarks>
public class AnimalStatus
{
    /// <summary>The ID of a record whose state is not known (one migrated from older data, say). Nothing new is given it.</summary>
    public const short UnknownId = 0;

    /// <summary>The ID of a record just created from the registration that named the animal.</summary>
    public const short NewId = 1;

    /// <summary>The ID of a record whose registration is being processed.</summary>
    public const short ProcessingId = 2;

    /// <summary>The ID of an active record.</summary>
    public const short ActiveId = 3;

    /// <summary>The ID of a suspended record: mostly suspended by hand, though some events may suspend it.</summary>
    public const short SuspendedId = 4;

    // For EF Core materialisation.
    protected AnimalStatus()
    {
    }

    public short Id { get; }

    /// <summary>Gets the code: UNKNOWN, NEW, PROCESSING, ACTIVE or SUSPENDED.</summary>
    public string Code { get; } = string.Empty;

    /// <summary>Gets the description.</summary>
    public string Description { get; } = string.Empty;

    /// <summary>Gets the description of a status ID, for messages.</summary>
    /// <param name="id">The status ID.</param>
    /// <returns>The description.</returns>
    public static string DescriptionOf(short id) => id switch
    {
        NewId => "New",
        ProcessingId => "Processing",
        ActiveId => "Active",
        SuspendedId => "Suspended",
        _ => "Unknown",
    };
}
