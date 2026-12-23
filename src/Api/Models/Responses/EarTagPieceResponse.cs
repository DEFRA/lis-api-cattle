// <copyright file="EarTagPieceResponse.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Models.Responses;

using Defra.Livestock.Api.Data.Entities;

/// <summary>
/// One physical tag (ear) of an ear tag number.
/// </summary>
public sealed class EarTagPieceResponse
{
    /// <summary>Gets which ear the piece is for: 1 or 2.</summary>
    public short ForTag { get; init; }

    /// <summary>Gets how the piece was ordered (CONVENTIONAL, EID, REINSTATEMENT, REPLICA or SLAUGHTER), when recorded.</summary>
    public string? OrderType { get; init; }

    /// <summary>Gets when the piece was ordered, when recorded.</summary>
    public DateTimeOffset? OrderDate { get; init; }

    /// <summary>Gets how many times the piece has been reprinted (replicas reported by the feed).</summary>
    public int ReprintCount { get; init; }

    /// <summary>Maps a piece to its response.</summary>
    /// <param name="piece">The piece.</param>
    /// <returns>The response.</returns>
    public static EarTagPieceResponse From(EarTagPiece piece)
    {
        ArgumentNullException.ThrowIfNull(piece);

        return new EarTagPieceResponse
        {
            ForTag = piece.ForTag,
            OrderType = piece.OrderType?.ToString().ToUpperInvariant(),
            OrderDate = piece.OrderDate,
            ReprintCount = piece.ReprintCount,
        };
    }
}
