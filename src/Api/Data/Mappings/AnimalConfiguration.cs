// <copyright file="AnimalConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class AnimalConfiguration : IEntityTypeConfiguration<Animal>
{
    public void Configure(EntityTypeBuilder<Animal> builder)
    {
        builder.ToTable("animal", "cattle");

        builder.HasKey(e => e.Id).HasName("animal_pk");

        // A bigint identity column: the database assigns the ID when the row is inserted.
        builder.Property(e => e.Id)
            .HasColumnName(nameof(Animal.Id).ToSnakeCase())
            .UseIdentityAlwaysColumn();

        // A copy of the current identity's tag. An ear tag is never issued to two animals.
        builder.Property(e => e.EarTag)
            .HasColumnName(nameof(Animal.EarTag).ToSnakeCase())
            .IsRequired();

        builder.HasIndex(e => e.EarTag)
            .IsUnique()
            .HasDatabaseName("animal_ear_tag_unique");

        builder.Property(e => e.StatusId)
            .HasColumnName("status_id")
            .IsRequired();

        builder.HasOne(e => e.Status)
            .WithMany()
            .HasForeignKey(e => e.StatusId)
            .HasConstraintName("animal_status_id_fk");

        builder.HasIndex(e => e.StatusId)
            .HasDatabaseName("animal_status_id_index");

        builder.Property(e => e.StatusReason)
            .HasColumnName(nameof(Animal.StatusReason).ToSnakeCase());

        builder.Property(e => e.StatusChangedBy)
            .HasColumnName(nameof(Animal.StatusChangedBy).ToSnakeCase());

        builder.Property(e => e.CtsStatus)
            .HasColumnName(nameof(Animal.CtsStatus).ToSnakeCase());

        builder.Property(e => e.DateBirth)
            .HasColumnName(nameof(Animal.DateBirth).ToSnakeCase());

        // The sex and breed are references to the cattle.sex and cattle.breed lookups. A breed code that matched no
        // breed leaves breed_id null, with the code recorded in an animal_error.
        builder.Property(e => e.SexId)
            .HasColumnName("sex_id")
            .IsRequired();

        builder.HasOne(e => e.Sex)
            .WithMany()
            .HasForeignKey(e => e.SexId)
            .HasConstraintName("animal_sex_id_fk");

        builder.Property(e => e.BreedId)
            .HasColumnName("breed_id");

        builder.HasOne(e => e.Breed)
            .WithMany()
            .HasForeignKey(e => e.BreedId)
            .HasConstraintName("animal_breed_id_fk");

        builder.HasIndex(e => e.BreedId)
            .HasDatabaseName("animal_breed_id_index");

        builder.Property(e => e.SubmissionId)
            .HasColumnName(nameof(Animal.SubmissionId).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.SubmissionAnimalId)
            .HasColumnName(nameof(Animal.SubmissionAnimalId).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.CreatedAt)
            .HasColumnName(nameof(Animal.CreatedAt).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.UpdatedAt)
            .HasColumnName(nameof(Animal.UpdatedAt).ToSnakeCase());

        builder.Property(e => e.CurrentCph)
            .HasColumnName(nameof(Animal.CurrentCph).ToSnakeCase());

        builder.HasIndex(e => e.CurrentCph)
            .HasDatabaseName("animal_current_cph_index");

        builder.Property(e => e.CurrentCphSince)
            .HasColumnName(nameof(Animal.CurrentCphSince).ToSnakeCase());

        builder.Property(e => e.BirthCph)
            .HasColumnName(nameof(Animal.BirthCph).ToSnakeCase());

        builder.Property(e => e.DateOfDeath)
            .HasColumnName(nameof(Animal.DateOfDeath).ToSnakeCase());

        builder.Property(e => e.DeathCph)
            .HasColumnName(nameof(Animal.DeathCph).ToSnakeCase());

        builder.Property(e => e.DeathReason)
            .HasColumnName(nameof(Animal.DeathReason).ToSnakeCase());

        builder.Ignore(e => e.IsDead);

        // Navigations, so a new animal points at its new submission and submission animal before either has an ID.
        builder.HasOne(e => e.Submission)
            .WithMany()
            .HasForeignKey(e => e.SubmissionId)
            .HasConstraintName("animal_submission_id_fk");

        builder.HasOne(e => e.SubmissionAnimal)
            .WithOne()
            .HasForeignKey<Animal>(e => e.SubmissionAnimalId)
            .HasConstraintName("animal_submission_animal_id_fk");

        builder.HasIndex(e => e.SubmissionAnimalId)
            .IsUnique()
            .HasDatabaseName("animal_submission_animal_id_unique");

        builder.HasMany(e => e.Errors)
            .WithOne()
            .HasForeignKey(err => err.AnimalId)
            .HasConstraintName("animal_error_animal_id_fk");

        builder.Navigation(e => e.Errors).HasField("errors");

        builder.HasMany(e => e.Identities)
            .WithOne()
            .HasForeignKey(i => i.AnimalId)
            .HasConstraintName("animal_identity_animal_id_fk");

        builder.Navigation(e => e.Identities).HasField("identities");

        builder.Ignore(e => e.CurrentIdentity);

        builder.HasMany(e => e.Relationships)
            .WithOne()
            .HasForeignKey(r => r.AnimalId)
            .HasConstraintName("animal_relationship_animal_id_fk");

        builder.Navigation(e => e.Relationships).HasField("relationships");

        builder.Ignore(e => e.GeneticDam);
        builder.Ignore(e => e.SurrogateDam);
        builder.Ignore(e => e.Sire);
    }
}
