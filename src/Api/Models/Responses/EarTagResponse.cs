// <copyright file="EarTagResponse.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Models.Responses;

using Defra.Livestock.Api.Data.Entities;

/// <summary>
/// An ear tag issued to a holding and its current status.
/// </summary>
public sealed class EarTagResponse
{
    /// <summary>Gets the ear tag number, without spaces (for example <c>UK123456700001</c>).</summary>
    public required string Tag { get; init; }

    /// <summary>Gets the CPH the tag was issued to (for example <c>12/345/6789</c>).</summary>
    public required string Cph { get; init; }

    /// <summary>Gets the status code: NEW, USED, CANCELLED or DEAD.</summary>
    public required string Status { get; init; }

    /// <summary>Gets a value indicating whether the tag can be allocated to an animal (only a NEW tag can).</summary>
    public bool IsAvailable { get; init; }

    /// <summary>Gets the herd mark, when recorded.</summary>
    public string? Herd { get; init; }

    /// <summary>Gets why the current status was set, when a reason was given.</summary>
    public string? StatusReason { get; init; }

    /// <summary>Gets who set the current status, when it was set through this API.</summary>
    public string? StatusChangedBy { get; init; }

    /// <summary>Gets the physical tags printed with this number, one per ear, in ear order.</summary>
    public IReadOnlyList<EarTagPieceResponse> Pieces { get; init; } = [];

    /// <summary>Maps an ear tag to its response.</summary>
    /// <param name="earTag">The ear tag.</param>
    /// <returns>The response.</returns>
    public static EarTagResponse From(EarTag earTag)
    {
        ArgumentNullException.ThrowIfNull(earTag);

        return new EarTagResponse
        {
            Tag = earTag.Tag,
            Cph = earTag.Cph,
            Status = earTag.Status.ToCode(),
            IsAvailable = earTag.IsAvailable,
            Herd = earTag.Herd,
            StatusReason = earTag.StatusReason,
            StatusChangedBy = earTag.StatusChangedBy,
            Pieces = earTag.Pieces.OrderBy(p => p.ForTag).Select(EarTagPieceResponse.From).ToList(),
        };
    }
}
