// <copyright file="EarTagConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class EarTagConfiguration : IEntityTypeConfiguration<EarTag>
{
    /// <summary>
    /// The shadow property mapped to Postgres's <c>xmin</c> system column, so two requests changing the same tag
    /// at once cannot both win: the second save fails with a concurrency exception.
    /// </summary>
    public const string RowVersion = "RowVersion";

    public void Configure(EntityTypeBuilder<EarTag> builder)
    {
        builder.ToTable("eartag", "eartag");

        builder.HasKey(e => e.Id).HasName("eartag_pk");

        // A bigint identity column: the database assigns the ID when the row is inserted.
        builder.Property(e => e.Id)
            .HasColumnName(nameof(EarTag.Id).ToSnakeCase())
            .UseIdentityAlwaysColumn();

        builder.Property(e => e.Tag)
            .HasColumnName(nameof(EarTag.Tag).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.Status)
            .HasColumnName(nameof(EarTag.Status).ToSnakeCase())
            .HasConversion<short>()
            .IsRequired();

        builder.Property(e => e.Cph)
            .HasColumnName(nameof(EarTag.Cph).ToSnakeCase())
            .IsRequired();

        // The lookup columns are named after the lookup (country, colour), like status.
        builder.Property(e => e.CountryId).HasColumnName("country");
        builder.Property(e => e.Herd).HasColumnName(nameof(EarTag.Herd).ToSnakeCase());
        builder.Property(e => e.ColourId).HasColumnName("colour");
        builder.Property(e => e.StatusReason).HasColumnName(nameof(EarTag.StatusReason).ToSnakeCase());
        builder.Property(e => e.StatusChangedBy).HasColumnName(nameof(EarTag.StatusChangedBy).ToSnakeCase());

        builder.Ignore(e => e.IsAvailable);

        // The pieces (one per ear) are loaded only when a query includes them.
        builder.HasMany(e => e.Pieces)
            .WithOne()
            .HasForeignKey(p => p.EarTagId)
            .HasConstraintName("eartag_piece_eartag_id_fk")
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property<uint>(RowVersion).IsRowVersion();

        builder.HasIndex(e => e.Tag)
            .IsUnique()
            .HasDatabaseName("eartag_tag_unique");

        builder.HasIndex(e => new { e.Cph, e.Status, e.Tag })
            .HasDatabaseName("eartag_cph_status_tag_index");
    }
}
