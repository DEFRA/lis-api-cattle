// <copyright file="CtsOutcomeRecorder.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Cts;

using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Validation;
using Defra.Livestock.Integrations.Cts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Records what CTS said on LIS's records: the CTS status of each animal a registration created, or of each
/// movement side a move bundle reported. LIS is the primary record, so nothing else changes: an animal stays pending
/// until its passport is issued, and a move CTS rejects stands in LIS, for reconciling.
/// </summary>
public sealed partial class CtsOutcomeRecorder(
    DbContext dbContext,
    TimeProvider timeProvider,
    ILogger<CtsOutcomeRecorder> logger)
    : ICtsOutcomeRecorder
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CtsOutcomeRecorder"/> class with the read-write context.
    /// </summary>
    /// <param name="dbContext">The read-write Postgres context.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public CtsOutcomeRecorder(CattleDbContext dbContext, TimeProvider timeProvider, ILogger<CtsOutcomeRecorder> logger)
        : this((DbContext)dbContext, timeProvider, logger)
    {
    }

    /// <inheritdoc />
    public async Task RecordAsync(CtsOutcome outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(
            ct => outcome.Kind == CtsRequestKinds.Births ? RecordBirthsAsync(outcome, ct) : RecordMovementsAsync(outcome, ct),
            cancellationToken);
    }

    /// <summary>The errors CTS gave, with the curated text the API's validation uses for each known code.</summary>
    private static IEnumerable<(string ErrorCode, string ErrorText)> CuratedErrors(CtsRowOutcome row) =>
        row.Causes.Select(c => (c.Code, ValidationRuleCodes.TryGetDescription(c.Code, out var curated) ? curated : c.Description));

    private static string? ErrorText(CtsRowOutcome row) =>
        row.Causes.Count == 0 ? null : string.Join("; ", row.Causes.Select(c => $"{c.Code}: {c.Description}"));

    private async Task RecordBirthsAsync(CtsOutcome outcome, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();

        var rows = outcome.Rows.ToDictionary(r => r.EarTag, StringComparer.Ordinal);
        var earTags = rows.Keys.ToList();
        var submissionId = await SubmissionIdAsync(outcome, cancellationToken);
        var animals = await dbContext.Set<Animal>()
            .Include(a => a.Errors)
            .Where(a => a.SubmissionId == submissionId)
            .FindByEarTagsAsync(earTags, cancellationToken);

        var now = timeProvider.GetUtcNow();
        var changed = animals.Count(a => a.Value.RecordCtsOutcome(rows[a.Key].Status, CuratedErrors(rows[a.Key]), now));
        await dbContext.SaveChangesAsync(cancellationToken);

        LogRecorded(outcome.Kind, outcome.SubmissionId, changed, outcome.Rows.Count - animals.Count);
    }

    private async Task RecordMovementsAsync(CtsOutcome outcome, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();

        var rows = outcome.Rows.ToDictionary(r => r.EarTag, StringComparer.Ordinal);
        var earTags = rows.Keys.ToList();
        var submissionId = await SubmissionIdAsync(outcome, cancellationToken);
        var sides = await (
                from movement in dbContext.Set<Movement>()
                join identity in dbContext.Set<AnimalIdentity>() on movement.AnimalId equals identity.AnimalId
                where (movement.OffSubmissionId == submissionId || movement.OnSubmissionId == submissionId)
                      && earTags.Contains(identity.EarTag)
                select new { Movement = movement, identity.EarTag })
            .ToListAsync(cancellationToken);

        var now = timeProvider.GetUtcNow();
        var changed = sides.Count(s => s.Movement.RecordCtsOutcome(submissionId, rows[s.EarTag].Status, ErrorText(rows[s.EarTag]), now));
        await dbContext.SaveChangesAsync(cancellationToken);

        LogRecorded(outcome.Kind, outcome.SubmissionId, changed, outcome.Rows.Count - sides.Select(s => s.EarTag).Distinct().Count());
    }

    // The outcome carries the submission's public reference; the LIS tables join on its internal ID. A submission
    // that is not found matches no rows, so nothing is recorded.
    private async Task<long> SubmissionIdAsync(CtsOutcome outcome, CancellationToken cancellationToken) =>
        await dbContext.Set<Submission>()
            .AsNoTracking()
            .Where(s => s.Reference == outcome.SubmissionId)
            .Select(s => s.Id)
            .SingleOrDefaultAsync(cancellationToken);

    [LoggerMessage(LogLevel.Information, "Recorded CTS's answer on the {Kind} of submission {SubmissionId}: {Changed} records changed, {Unmatched} ear tags matched nothing in LIS")]
    private partial void LogRecorded(string kind, Guid submissionId, int changed, int unmatched);
}
