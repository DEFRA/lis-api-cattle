// <copyright file="EarTagPiece.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// One physical tag of an <see cref="EarTag"/>: a tag number is printed on two tags, one for each ear, and each can be
/// a different tag specification, made by a different manufacturer, on a different order. The status belongs to the
/// tag number, not to a piece; a replica belongs to the piece that was reprinted.
/// </summary>
public class EarTagPiece
{
    public EarTagPiece(
        short forTag,
        long? tagSpecificationId = null,
        long? manufacturerId = null,
        EarTagOrderType? orderType = null,
        DateTimeOffset? orderDate = null,
        string? defraRef = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(forTag);

        if (orderType is { } type && !Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(orderType), orderType, "Unknown ear tag order type.");
        }

        ForTag = forTag;
        TagSpecificationId = tagSpecificationId;
        ManufacturerId = manufacturerId;
        OrderType = orderType;

        // Postgres stores the instant; Npgsql writes only UTC values to timestamptz.
        OrderDate = orderDate?.ToUniversalTime();
        DefraRef = string.IsNullOrWhiteSpace(defraRef) ? null : defraRef.Trim();
    }

    // For EF Core materialisation.
    private EarTagPiece()
    {
    }

    public long Id { get; }

    public long EarTagId { get; }

    /// <summary>Gets which ear the piece is for: 1 for the first, 2 for the second (the feed's <c>For_Tag</c>).</summary>
    public short ForTag { get; private set; }

    public long? TagSpecificationId { get; private set; }

    public long? ManufacturerId { get; private set; }

    public EarTagOrderType? OrderType { get; private set; }

    public DateTimeOffset? OrderDate { get; private set; }

    public string? DefraRef { get; private set; }

    /// <summary>Gets how many times this piece has been reprinted (the feed's <c>Tag_Replica_Count</c>).</summary>
    public int ReprintCount { get; private set; }

    /// <summary>
    /// Takes the reprint count the feed reports for this piece. The feed sends the total, not a step, so the count
    /// only ever rises: a replayed or reissued replica leaves it where it is.
    /// </summary>
    /// <param name="replicaCount">The total number of reprints the feed reports.</param>
    internal void RecordReplicaCount(int replicaCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(replicaCount);
        ReprintCount = Math.Max(ReprintCount, replicaCount);
    }
}
