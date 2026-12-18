// <copyright file="AnimalRelationshipConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class AnimalRelationshipConfiguration : IEntityTypeConfiguration<AnimalRelationship>
{
    public void Configure(EntityTypeBuilder<AnimalRelationship> builder)
    {
        builder.ToTable("animal_relationship", "cattle");

        builder.HasKey(e => e.Id).HasName("animal_relationship_pk");

        // A bigint identity column: the database assigns the ID when the row is inserted.
        builder.Property(e => e.Id)
            .HasColumnName(nameof(AnimalRelationship.Id).ToSnakeCase())
            .UseIdentityAlwaysColumn();

        builder.Property(e => e.AnimalId)
            .HasColumnName(nameof(AnimalRelationship.AnimalId).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.RelationshipTypeId)
            .HasColumnName("relationship_type_id")
            .IsRequired();

        builder.HasOne<RelationshipType>()
            .WithMany()
            .HasForeignKey(e => e.RelationshipTypeId)
            .HasConstraintName("animal_relationship_relationship_type_id_fk");

        // One genetic dam, one surrogate dam and one sire per calf.
        builder.HasIndex(e => new { e.AnimalId, e.RelationshipTypeId })
            .IsUnique()
            .HasDatabaseName("animal_relationship_animal_id_relationship_type_id_unique");

        builder.Property(e => e.RelatedEarTag)
            .HasColumnName(nameof(AnimalRelationship.RelatedEarTag).ToSnakeCase());

        builder.HasIndex(e => e.RelatedEarTag)
            .HasDatabaseName("animal_relationship_related_ear_tag_index");

        // The parent's record, null while LIS holds no animal by its tag. Deleting a parent never removes the link.
        builder.Property(e => e.RelatedAnimalId)
            .HasColumnName(nameof(AnimalRelationship.RelatedAnimalId).ToSnakeCase());

        builder.HasOne(e => e.RelatedAnimal)
            .WithMany()
            .HasForeignKey(e => e.RelatedAnimalId)
            .HasConstraintName("animal_relationship_related_animal_id_fk")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => new { e.RelatedAnimalId, e.RelationshipTypeId })
            .HasDatabaseName("animal_relationship_related_animal_id_index");

        builder.Property(e => e.RelatedName)
            .HasColumnName(nameof(AnimalRelationship.RelatedName).ToSnakeCase());

        builder.Property(e => e.CreatedAt)
            .HasColumnName(nameof(AnimalRelationship.CreatedAt).ToSnakeCase())
            .IsRequired();

        builder.Ignore(e => e.IsLinked);
    }
}
