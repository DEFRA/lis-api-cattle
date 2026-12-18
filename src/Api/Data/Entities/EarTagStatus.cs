// <copyright file="EarTagStatus.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// Where an ear tag is in its lifecycle. The values are the ids of the <c>eartag.status</c> lookup rows, which are
/// assigned explicitly so they match in every environment. Reinstatement and replica are not statuses: they are
/// things that happen to a tag (see <see cref="EarTag.Reinstate"/> and <see cref="EarTag.RecordReplica"/>).
/// </summary>
public enum EarTagStatus : short
{
    /// <summary>Issued and not yet allocated to an animal; the only status in which a tag is available.</summary>
    New = 1,

    /// <summary>Cancelled before it was used. Final, unless reinstated because it was cancelled by mistake.</summary>
    Cancelled = 2,

    /// <summary>Allocated to a living animal.</summary>
    Used = 3,

    /// <summary>Its animal has died. Final, unless resurrected because the animal was found alive.</summary>
    Dead = 4,
}
