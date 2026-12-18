// <copyright file="SexConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class SexConfiguration : IEntityTypeConfiguration<Sex>
{
    public void Configure(EntityTypeBuilder<Sex> builder)
    {
        builder.ToTable("sex", "cattle");

        builder.HasKey(e => e.Id).HasName("sex_pk");

        // Assigned explicitly by the changelog: never generated.
        builder.Property(e => e.Id)
            .HasColumnName(nameof(Sex.Id).ToSnakeCase())
            .ValueGeneratedNever();

        builder.Property(e => e.Description)
            .HasColumnName(nameof(Sex.Description).ToSnakeCase())
            .IsRequired();

        builder.HasIndex(e => e.Description)
            .IsUnique()
            .HasDatabaseName("sex_description_unique");
    }
}
