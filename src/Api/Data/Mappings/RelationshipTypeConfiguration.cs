// <copyright file="RelationshipTypeConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class RelationshipTypeConfiguration : IEntityTypeConfiguration<RelationshipType>
{
    public void Configure(EntityTypeBuilder<RelationshipType> builder)
    {
        builder.ToTable("relationship_type", "cattle");

        builder.HasKey(e => e.Id).HasName("relationship_type_pk");

        // Assigned explicitly by the changelog: never generated.
        builder.Property(e => e.Id)
            .HasColumnName(nameof(RelationshipType.Id).ToSnakeCase())
            .ValueGeneratedNever();

        builder.Property(e => e.Code)
            .HasColumnName(nameof(RelationshipType.Code).ToSnakeCase())
            .IsRequired();

        builder.HasIndex(e => e.Code)
            .IsUnique()
            .HasDatabaseName("relationship_type_code_unique");

        builder.Property(e => e.Description)
            .HasColumnName(nameof(RelationshipType.Description).ToSnakeCase())
            .IsRequired();
    }
}
