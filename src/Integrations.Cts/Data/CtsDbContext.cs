// <copyright file="CtsDbContext.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts.Data;

using Microsoft.EntityFrameworkCore;

/// <summary>
/// The CTS integration's own context, on the <c>cts</c> schema only, so retiring CTS means dropping that schema.
/// </summary>
public sealed class CtsDbContext(DbContextOptions<CtsDbContext> options) : DbContext(options)
{
    /// <summary>The schema every CTS table is in.</summary>
    public const string Schema = "cts";

    /// <summary>Gets the CTS requests.</summary>
    public DbSet<CtsRequest> Requests => Set<CtsRequest>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<CtsRequest>(request =>
        {
            request.ToTable("request");
            request.HasKey(r => r.Id);
            request.Property(r => r.Id).HasColumnName("id").UseIdentityAlwaysColumn();

            // The submission's public reference: a plain value, with no foreign key into the LIS schemas.
            request.Property(r => r.SubmissionId).HasColumnName("submission_reference");
            request.Property(r => r.Kind).HasColumnName("kind");
            request.Property(r => r.TxnId).HasColumnName("txn_id");
            request.Property(r => r.Operation).HasColumnName("operation");
            request.Property(r => r.Payload).HasColumnName("payload");
            request.Property(r => r.Status).HasColumnName("status");
            request.Property(r => r.ReceiptNumber).HasColumnName("receipt_number");
            request.Property(r => r.SentAt).HasColumnName("sent_at");
            request.Property(r => r.LastPolledAt).HasColumnName("last_polled_at");
            request.Property(r => r.PollCount).HasColumnName("poll_count");
            request.Property(r => r.CompletedAt).HasColumnName("completed_at");
            request.Property(r => r.ErrorCode).HasColumnName("error_code");
            request.Property(r => r.ErrorText).HasColumnName("error_text");
            request.Property(r => r.CreatedAt).HasColumnName("created_at");
            request.Property(r => r.UpdatedAt).HasColumnName("updated_at");
            request.HasIndex(r => new { r.SubmissionId, r.Kind }).IsUnique();
        });
    }
}
