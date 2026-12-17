// <copyright file="MovementErrorConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class MovementErrorConfiguration : IEntityTypeConfiguration<MovementError>
{
    public void Configure(EntityTypeBuilder<MovementError> builder)
    {
        builder.ToTable("movement_errors", "public");

        builder.HasKey(e => e.Id).HasName("movement_error_pk");

        // The entity creates its own ID, so an error added to a movement that is already stored is inserted rather
        // than mistaken for an existing row.
        builder.Property(e => e.Id)
            .HasColumnName(nameof(MovementError.Id).ToSnakeCase())
            .ValueGeneratedNever();

        builder.Property(e => e.MovementId)
            .HasColumnName(nameof(MovementError.MovementId).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.ErrorCode)
            .HasColumnName(nameof(MovementError.ErrorCode).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.ErrorText)
            .HasColumnName(nameof(MovementError.ErrorText).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.Source)
            .HasColumnName(nameof(MovementError.Source).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.CreatedAt)
            .HasColumnName(nameof(MovementError.CreatedAt).ToSnakeCase())
            .IsRequired();

        // A journey breaks each rule at most once, and recording the same CTS response twice must not store it twice.
        builder.HasIndex(e => new { e.MovementId, e.ErrorCode })
            .IsUnique()
            .HasDatabaseName("movement_error_movement_id_error_code_unique");
    }
}
