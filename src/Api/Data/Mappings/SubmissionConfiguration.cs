// <copyright file="SubmissionConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class SubmissionConfiguration : IEntityTypeConfiguration<Submission>
{
    public const string RowVersion = "RowVersion";

    public void Configure(EntityTypeBuilder<Submission> builder)
    {
        builder.ToTable("submission", "intake");

        builder.HasKey(e => e.Id).HasName("submission_pk");

        // A bigint identity column: the database assigns the ID when the row is inserted.
        builder.Property(e => e.Id)
            .HasColumnName(nameof(Submission.Id).ToSnakeCase())
            .UseIdentityAlwaysColumn();

        builder.Property(e => e.Reference)
            .HasColumnName(nameof(Submission.Reference).ToSnakeCase())
            .IsRequired();

        builder.HasIndex(e => e.Reference)
            .IsUnique()
            .HasDatabaseName("submission_reference_unique");

        builder.Property(e => e.ClientReference)
            .HasColumnName(nameof(Submission.ClientReference).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.CountyParishHolding)
            .HasColumnName(nameof(Submission.CountyParishHolding).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.SubmittedBy)
            .HasColumnName(nameof(Submission.SubmittedBy).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.Status)
            .HasColumnName(nameof(Submission.Status).ToSnakeCase());

        builder.Property(e => e.Type)
            .HasColumnName("submission_type")
            .IsRequired();

        builder.Property(e => e.CreatedAt)
            .HasColumnName(nameof(Submission.CreatedAt).ToSnakeCase())
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(e => e.UpdatedAt)
            .HasColumnName(nameof(Submission.UpdatedAt).ToSnakeCase());

        builder.Property(e => e.CorrelationId)
            .HasColumnName(nameof(Submission.CorrelationId).ToSnakeCase());

        builder.Property(e => e.ErrorCode)
            .HasColumnName(nameof(Submission.ErrorCode).ToSnakeCase());

        builder.Property(e => e.ErrorText)
            .HasColumnName(nameof(Submission.ErrorText).ToSnakeCase());

        builder.Property(e => e.CompletedAt)
            .HasColumnName(nameof(Submission.CompletedAt).ToSnakeCase());

        // Postgres row version (the xmin system column), so a save that overwrites another writer's change fails.
        builder.Property<uint>(RowVersion)
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .IsRowVersion();

        builder.HasIndex(e => e.ClientReference)
            .HasDatabaseName("submission_client_reference_index");

        builder.HasIndex(e => e.CountyParishHolding)
            .HasDatabaseName("submission_county_parish_holding_index");

        builder.HasMany(e => e.Animals)
            .WithOne(a => a.Submission)
            .HasForeignKey(a => a.SubmissionId)
            .HasConstraintName("submission_animal_submission_id_fk");
    }
}
