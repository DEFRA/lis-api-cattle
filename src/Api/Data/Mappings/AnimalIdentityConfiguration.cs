// <copyright file="AnimalIdentityConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class AnimalIdentityConfiguration : IEntityTypeConfiguration<AnimalIdentity>
{
    public void Configure(EntityTypeBuilder<AnimalIdentity> builder)
    {
        builder.ToTable("animal_identity", "cattle");

        builder.HasKey(e => e.Id).HasName("animal_identity_pk");

        // A bigint identity column: the database assigns the ID when the row is inserted.
        builder.Property(e => e.Id)
            .HasColumnName(nameof(AnimalIdentity.Id).ToSnakeCase())
            .UseIdentityAlwaysColumn();

        builder.Property(e => e.AnimalId)
            .HasColumnName(nameof(AnimalIdentity.AnimalId).ToSnakeCase())
            .IsRequired();

        builder.HasIndex(e => e.AnimalId, "animal_identity_animal_id_index");

        builder.Property(e => e.IdentityTypeId)
            .HasColumnName("identity_type_id")
            .IsRequired();

        builder.HasOne<IdentityType>()
            .WithMany()
            .HasForeignKey(e => e.IdentityTypeId)
            .HasConstraintName("animal_identity_identity_type_id_fk");

        // A tag only ever identifies one animal.
        builder.Property(e => e.EarTag)
            .HasColumnName(nameof(AnimalIdentity.EarTag).ToSnakeCase())
            .IsRequired();

        builder.HasIndex(e => e.EarTag)
            .IsUnique()
            .HasDatabaseName("animal_identity_ear_tag_unique");

        // The issued tag in eartag.eartag, null for a tag LIS did not issue.
        builder.Property(e => e.EarTagId)
            .HasColumnName("eartag_id");

        builder.HasOne(e => e.IssuedTag)
            .WithMany()
            .HasForeignKey(e => e.EarTagId)
            .HasConstraintName("animal_identity_eartag_id_fk");

        builder.HasIndex(e => e.EarTagId)
            .IsUnique()
            .HasDatabaseName("animal_identity_eartag_id_unique");

        builder.Property(e => e.ValidFrom)
            .HasColumnName(nameof(AnimalIdentity.ValidFrom).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.ValidTo)
            .HasColumnName(nameof(AnimalIdentity.ValidTo).ToSnakeCase());

        // An animal has one current tag at most.
        builder.HasIndex(e => e.AnimalId, "animal_identity_current_unique")
            .IsUnique()
            .HasFilter("valid_to is null");

        builder.Property(e => e.CreatedAt)
            .HasColumnName(nameof(AnimalIdentity.CreatedAt).ToSnakeCase())
            .IsRequired();

        builder.Ignore(e => e.IsCurrent);
    }
}
