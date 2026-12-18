// <copyright file="IdentityTypeConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class IdentityTypeConfiguration : IEntityTypeConfiguration<IdentityType>
{
    public void Configure(EntityTypeBuilder<IdentityType> builder)
    {
        builder.ToTable("identity_type", "cattle");

        builder.HasKey(e => e.Id).HasName("identity_type_pk");

        // Assigned explicitly by the changelog: never generated.
        builder.Property(e => e.Id)
            .HasColumnName(nameof(IdentityType.Id).ToSnakeCase())
            .ValueGeneratedNever();

        builder.Property(e => e.Code)
            .HasColumnName(nameof(IdentityType.Code).ToSnakeCase())
            .IsRequired();

        builder.HasIndex(e => e.Code)
            .IsUnique()
            .HasDatabaseName("identity_type_code_unique");

        builder.Property(e => e.Description)
            .HasColumnName(nameof(IdentityType.Description).ToSnakeCase())
            .IsRequired();
    }
}
