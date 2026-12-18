// <copyright file="AnimalStatusHistoryConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class AnimalStatusHistoryConfiguration : IEntityTypeConfiguration<AnimalStatusHistory>
{
    public void Configure(EntityTypeBuilder<AnimalStatusHistory> builder)
    {
        // Written only by the database's status trigger, which refuses any other write.
        builder.ToTable("animal_status_history", "cattle");

        builder.HasKey(e => e.Id).HasName("animal_status_history_pk");

        builder.Property(e => e.Id)
            .HasColumnName(nameof(AnimalStatusHistory.Id).ToSnakeCase())
            .UseIdentityAlwaysColumn();

        builder.Property(e => e.AnimalId)
            .HasColumnName(nameof(AnimalStatusHistory.AnimalId).ToSnakeCase())
            .IsRequired();

        builder.HasOne<Animal>()
            .WithMany()
            .HasForeignKey(e => e.AnimalId)
            .HasConstraintName("animal_status_history_animal_id_fk");

        builder.HasIndex(e => new { e.AnimalId, e.CreatedAt })
            .HasDatabaseName("animal_status_history_animal_id_created_at_index");

        builder.Property(e => e.PreviousStatusId)
            .HasColumnName("previous_status_id");

        builder.HasOne<AnimalStatus>()
            .WithMany()
            .HasForeignKey(e => e.PreviousStatusId)
            .HasConstraintName("animal_status_history_previous_status_id_fk");

        builder.Property(e => e.StatusId)
            .HasColumnName("status_id")
            .IsRequired();

        builder.HasOne<AnimalStatus>()
            .WithMany()
            .HasForeignKey(e => e.StatusId)
            .HasConstraintName("animal_status_history_status_id_fk");

        builder.Property(e => e.Reason)
            .HasColumnName(nameof(AnimalStatusHistory.Reason).ToSnakeCase());

        builder.Property(e => e.ChangedBy)
            .HasColumnName(nameof(AnimalStatusHistory.ChangedBy).ToSnakeCase());

        builder.Property(e => e.CreatedAt)
            .HasColumnName(nameof(AnimalStatusHistory.CreatedAt).ToSnakeCase())
            .IsRequired();
    }
}
