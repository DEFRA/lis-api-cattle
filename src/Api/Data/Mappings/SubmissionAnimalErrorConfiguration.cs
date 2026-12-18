// <copyright file="SubmissionAnimalErrorConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Sdk.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public class SubmissionAnimalErrorConfiguration : IEntityTypeConfiguration<SubmissionAnimalError>
{
    public void Configure(EntityTypeBuilder<SubmissionAnimalError> builder)
    {
        builder.ToTable("submission_animal_error", "intake");

        builder.HasKey(e => e.Id).HasName("submission_animal_error_pk");

        // A bigint identity column: the database assigns the ID when the row is inserted.
        builder.Property(e => e.Id)
            .HasColumnName(nameof(SubmissionAnimalError.Id).ToSnakeCase())
            .UseIdentityAlwaysColumn();

        builder.Property(e => e.AnimalId)
            .HasColumnName("submission_animal_id")
            .IsRequired();

        builder.Property(e => e.ErrorCode)
            .HasColumnName(nameof(SubmissionAnimalError.ErrorCode).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.ErrorText)
            .HasColumnName(nameof(SubmissionAnimalError.ErrorText).ToSnakeCase())
            .IsRequired();

        builder.Property(e => e.CreatedAt)
            .HasColumnName(nameof(SubmissionAnimalError.CreatedAt).ToSnakeCase())
            .HasDefaultValueSql("now()");
    }
}
