// <copyright file="AnimalStatusHistory.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// One entry in an animal record's status history (<c>cattle.animal_status_history</c>): the status it was created
/// in, or a change from one status to another, with why and who. Read-only: the rows are written only by the
/// database, when an animal is created or its status changes.
/// </summary>
public class AnimalStatusHistory
{
    // For EF Core materialisation.
    protected AnimalStatusHistory()
    {
    }

    public long Id { get; }

    public long AnimalId { get; }

    /// <summary>Gets the status before the change, or <see langword="null"/> for the status the animal was created in.</summary>
    public short? PreviousStatusId { get; }

    /// <summary>Gets the status after the change (see <see cref="AnimalStatus"/>).</summary>
    public short StatusId { get; }

    public string? Reason { get; }

    public string? ChangedBy { get; }

    public DateTimeOffset CreatedAt { get; }
}
