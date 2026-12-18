// <copyright file="BreedConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class BreedConfiguration : IEntityTypeConfiguration<Breed>
{
    public void Configure(EntityTypeBuilder<Breed> builder)
    {
        builder.ToTable("breed", "cattle");

        builder.HasKey(e => e.Id).HasName("breed_pk");

        // CTS's BRD_ID, loaded by the changelog: never generated.
        builder.Property(e => e.Id)
            .HasColumnName(nameof(Breed.Id).ToSnakeCase())
            .ValueGeneratedNever();

        builder.Property(e => e.Code)
            .HasColumnName(nameof(Breed.Code).ToSnakeCase())
            .HasMaxLength(5)
            .IsRequired();

        builder.HasIndex(e => e.Code)
            .IsUnique()
            .HasDatabaseName("breed_code_unique");

        builder.Property(e => e.Description).HasColumnName(nameof(Breed.Description).ToSnakeCase()).HasMaxLength(40).IsRequired();
        builder.Property(e => e.IsDairy).HasColumnName(nameof(Breed.IsDairy).ToSnakeCase());
        builder.Property(e => e.IsAvailable).HasColumnName(nameof(Breed.IsAvailable).ToSnakeCase());
    }
}
