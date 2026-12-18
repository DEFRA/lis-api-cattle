// <copyright file="AnimalStatusConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class AnimalStatusConfiguration : IEntityTypeConfiguration<AnimalStatus>
{
    public void Configure(EntityTypeBuilder<AnimalStatus> builder)
    {
        builder.ToTable("animal_status", "cattle");

        builder.HasKey(e => e.Id).HasName("animal_status_pk");

        // Assigned explicitly by the changelog: never generated.
        builder.Property(e => e.Id)
            .HasColumnName(nameof(AnimalStatus.Id).ToSnakeCase())
            .ValueGeneratedNever();

        builder.Property(e => e.Code)
            .HasColumnName(nameof(AnimalStatus.Code).ToSnakeCase())
            .IsRequired();

        builder.HasIndex(e => e.Code)
            .IsUnique()
            .HasDatabaseName("animal_status_code_unique");

        builder.Property(e => e.Description)
            .HasColumnName(nameof(AnimalStatus.Description).ToSnakeCase())
            .IsRequired();
    }
}
