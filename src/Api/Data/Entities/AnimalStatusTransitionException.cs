// <copyright file="AnimalStatusTransitionException.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// Thrown when an animal record is asked to make a status change its current status does not allow.
/// </summary>
public sealed class AnimalStatusTransitionException : InvalidOperationException
{
    public AnimalStatusTransitionException(string earTag, short statusId, string action)
        : base($"Animal '{earTag}' cannot be {action} because its status is {AnimalStatus.DescriptionOf(statusId)}.")
    {
        EarTag = earTag;
        StatusId = statusId;
    }

    public string EarTag { get; }

    /// <summary>Gets the status the animal is in (see <see cref="AnimalStatus"/>).</summary>
    public short StatusId { get; }
}
