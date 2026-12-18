// <copyright file="MovementConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class MovementConfiguration : IEntityTypeConfiguration<Movement>
{
    public void Configure(EntityTypeBuilder<Movement> builder)
    {
        // movement_history is written by the movement_side_history trigger, not by EF.
        builder.ToTable("movement", "movement");

        builder.HasKey(e => e.Id).HasName("movement_pk");

        // A bigint identity column: the database assigns the ID when the row is inserted.
        builder.Property(e => e.Id)
            .HasColumnName(nameof(Movement.Id).ToSnakeCase())
            .UseIdentityAlwaysColumn();

        builder.Property(e => e.AnimalId)
            .HasColumnName(nameof(Movement.AnimalId).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.Reason)
            .HasColumnName(nameof(Movement.Reason).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.OffCph).HasColumnName(nameof(Movement.OffCph).ToSnakeCase());
        builder.Property(e => e.OffDate).HasColumnName(nameof(Movement.OffDate).ToSnakeCase());
        builder.Property(e => e.OffReportedAt).HasColumnName(nameof(Movement.OffReportedAt).ToSnakeCase());
        builder.Property(e => e.OffStatus).HasColumnName(nameof(Movement.OffStatus).ToSnakeCase());
        builder.Property(e => e.OffConfirmedAt).HasColumnName(nameof(Movement.OffConfirmedAt).ToSnakeCase());
        builder.Property(e => e.OffConfirmedBy).HasColumnName(nameof(Movement.OffConfirmedBy).ToSnakeCase());
        builder.Property(e => e.OffSubmissionId).HasColumnName(nameof(Movement.OffSubmissionId).ToSnakeCase());
        builder.Property(e => e.OffCtsStatus).HasColumnName(nameof(Movement.OffCtsStatus).ToSnakeCase());
        builder.Property(e => e.OffCtsError).HasColumnName(nameof(Movement.OffCtsError).ToSnakeCase());

        builder.Property(e => e.OnCph).HasColumnName(nameof(Movement.OnCph).ToSnakeCase());
        builder.Property(e => e.OnDate).HasColumnName(nameof(Movement.OnDate).ToSnakeCase());
        builder.Property(e => e.OnReportedAt).HasColumnName(nameof(Movement.OnReportedAt).ToSnakeCase());
        builder.Property(e => e.OnStatus).HasColumnName(nameof(Movement.OnStatus).ToSnakeCase());
        builder.Property(e => e.OnConfirmedAt).HasColumnName(nameof(Movement.OnConfirmedAt).ToSnakeCase());
        builder.Property(e => e.OnConfirmedBy).HasColumnName(nameof(Movement.OnConfirmedBy).ToSnakeCase());
        builder.Property(e => e.OnSubmissionId).HasColumnName(nameof(Movement.OnSubmissionId).ToSnakeCase());
        builder.Property(e => e.OnCtsStatus).HasColumnName(nameof(Movement.OnCtsStatus).ToSnakeCase());
        builder.Property(e => e.OnCtsError).HasColumnName(nameof(Movement.OnCtsError).ToSnakeCase());

        builder.Property(e => e.LastChangedBy)
            .HasColumnName(nameof(Movement.LastChangedBy).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.CreatedAt)
            .HasColumnName(nameof(Movement.CreatedAt).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.UpdatedAt)
            .HasColumnName(nameof(Movement.UpdatedAt).ToSnakeCase());

        builder.Ignore(e => e.IsAwaitingOn);

        builder.HasIndex(e => e.AnimalId).HasDatabaseName("movement_animal_id_index");
        builder.HasIndex(e => e.OffSubmissionId).HasDatabaseName("movement_off_submission_id_index");
        builder.HasIndex(e => e.OnSubmissionId).HasDatabaseName("movement_on_submission_id_index");
        builder.HasIndex(e => e.OffCph).HasDatabaseName("movement_off_cph_index");
        builder.HasIndex(e => e.OnCph).HasDatabaseName("movement_on_cph_index");

        // Navigations, so a new journey points at its animal and submission before either has an ID.
        builder.HasOne(e => e.Animal)
            .WithMany()
            .HasForeignKey(e => e.AnimalId)
            .HasConstraintName("movement_animal_id_fk");

        builder.HasOne(e => e.OffSubmission)
            .WithMany()
            .HasForeignKey(e => e.OffSubmissionId)
            .HasConstraintName("movement_off_submission_id_fk");

        builder.HasOne(e => e.OnSubmission)
            .WithMany()
            .HasForeignKey(e => e.OnSubmissionId)
            .HasConstraintName("movement_on_submission_id_fk");

        builder.HasMany(e => e.Errors)
            .WithOne()
            .HasForeignKey(err => err.MovementId)
            .HasConstraintName("movement_error_movement_id_fk");

        builder.Navigation(e => e.Errors).HasField("errors");
    }
}
