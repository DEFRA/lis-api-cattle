// <copyright file="AnimalErrorConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class AnimalErrorConfiguration : IEntityTypeConfiguration<AnimalError>
{
    public void Configure(EntityTypeBuilder<AnimalError> builder)
    {
        builder.ToTable("animal_error", "cattle");

        builder.HasKey(e => e.Id).HasName("animal_error_pk");

        // A bigint identity column: the database assigns the ID when the row is inserted.
        builder.Property(e => e.Id)
            .HasColumnName(nameof(AnimalError.Id).ToSnakeCase())
            .UseIdentityAlwaysColumn();

        builder.Property(e => e.AnimalId)
            .HasColumnName(nameof(AnimalError.AnimalId).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.ErrorCode)
            .HasColumnName(nameof(AnimalError.ErrorCode).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.ErrorText)
            .HasColumnName(nameof(AnimalError.ErrorText).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.Source)
            .HasColumnName(nameof(AnimalError.Source).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.CreatedAt)
            .HasColumnName(nameof(AnimalError.CreatedAt).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.InvalidValue)
            .HasColumnName(nameof(AnimalError.InvalidValue).ToSnakeCase());

        // Recording the same CTS response twice must not store the same error twice.
        builder.HasIndex(e => new { e.AnimalId, e.ErrorCode })
            .IsUnique()
            .HasDatabaseName("animal_error_animal_id_error_code_unique");
    }
}
