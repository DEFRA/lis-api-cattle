// <copyright file="EarTagPieceConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class EarTagPieceConfiguration : IEntityTypeConfiguration<EarTagPiece>
{
    public void Configure(EntityTypeBuilder<EarTagPiece> builder)
    {
        builder.ToTable("eartag_piece", "eartag");

        builder.HasKey(e => e.Id).HasName("eartag_piece_pk");

        builder.Property(e => e.Id)
            .HasColumnName(nameof(EarTagPiece.Id).ToSnakeCase())
            .UseIdentityAlwaysColumn();

        // Named explicitly: snake-casing EarTagId would give ear_tag_id.
        builder.Property(e => e.EarTagId)
            .HasColumnName("eartag_id")
            .IsRequired();

        builder.Property(e => e.ForTag)
            .HasColumnName(nameof(EarTagPiece.ForTag).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.TagSpecificationId).HasColumnName(nameof(EarTagPiece.TagSpecificationId).ToSnakeCase());
        builder.Property(e => e.ManufacturerId).HasColumnName(nameof(EarTagPiece.ManufacturerId).ToSnakeCase());
        builder.Property(e => e.OrderType)
            .HasColumnName(nameof(EarTagPiece.OrderType).ToSnakeCase())
            .HasConversion<short?>();
        builder.Property(e => e.OrderDate).HasColumnName(nameof(EarTagPiece.OrderDate).ToSnakeCase());
        builder.Property(e => e.DefraRef).HasColumnName(nameof(EarTagPiece.DefraRef).ToSnakeCase());

        builder.Property(e => e.ReprintCount)
            .HasColumnName(nameof(EarTagPiece.ReprintCount).ToSnakeCase())
            .IsRequired();

        builder.HasIndex(e => new { e.EarTagId, e.ForTag })
            .IsUnique()
            .HasDatabaseName("eartag_piece_eartag_id_for_tag_unique");
    }
}
