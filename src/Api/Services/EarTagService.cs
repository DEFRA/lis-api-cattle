// <copyright file="EarTagService.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Services;

using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Interfaces;
using Defra.Livestock.Api.Models.Responses;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.EntityFrameworkCore;

public class EarTagService : IEarTagService
{
    private readonly DbContext dbContext;
    private readonly DbContext readDbContext;

    /// <summary>
    /// Initializes a new instance of the <see cref="EarTagService"/> class. Reads run on the read-only context (the
    /// cluster's reader endpoint); status changes read and write on the read-write context.
    /// </summary>
    /// <param name="dbContext">The read-write context.</param>
    /// <param name="readDbContext">The read-only context.</param>
    public EarTagService(CattleDbContext dbContext, CattleReadDbContext readDbContext)
        : this((DbContext)dbContext, (DbContext)readDbContext)
    {
    }

    public EarTagService(DbContext dbContext, DbContext readDbContext)
    {
        this.dbContext = dbContext;
        this.readDbContext = readDbContext;
    }

    public async Task<IReadOnlyList<EarTagSummaryResponse>> GetForHoldingAsync(
        string cph,
        string? status,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cph);

        var query = readDbContext.Set<EarTag>().AsNoTracking().Where(t => t.Cph == cph);

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!EarTagStatusCodes.TryParse(status, out var parsed))
            {
                throw new ArgumentException(
                    $"Unknown ear tag status '{status}'. Use one of: {string.Join(", ", EarTagStatusCodes.All)}.",
                    nameof(status));
            }

            query = query.Where(t => t.Status == parsed);
        }

        var tags = await query
            .OrderBy(t => t.Tag)
            .Select(t => new { t.Tag, t.Status })
            .ToListAsync(cancellationToken);
        return tags.Select(t => new EarTagSummaryResponse { Tag = t.Tag, Status = t.Status.ToCode() }).ToList();
    }

    public async Task<EarTagResponse> GetAsync(string tag, CancellationToken cancellationToken) =>
        EarTagResponse.From(await FindAsync(readDbContext.Set<EarTag>().AsNoTracking().Include(t => t.Pieces), tag, cancellationToken));

    public Task<EarTagResponse> MarkUsedAsync(string tag, string changedBy, CancellationToken cancellationToken) =>
        ChangeStatusAsync(tag, earTag => earTag.MarkUsed(changedBy), cancellationToken);

    public Task<EarTagResponse> CancelAsync(string tag, string reason, string changedBy, CancellationToken cancellationToken) =>
        ChangeStatusAsync(tag, earTag => earTag.Cancel(reason, changedBy), cancellationToken);

    public Task<EarTagResponse> ReinstateAsync(string tag, string? reason, string changedBy, CancellationToken cancellationToken) =>
        ChangeStatusAsync(tag, earTag => earTag.Reinstate(reason, changedBy), cancellationToken);

    public Task<EarTagResponse> RecordDeathAsync(string tag, string? reason, string changedBy, CancellationToken cancellationToken) =>
        ChangeStatusAsync(tag, earTag => earTag.RecordDeath(reason, changedBy), cancellationToken);

    public Task<EarTagResponse> ResurrectAsync(string tag, string? reason, string changedBy, CancellationToken cancellationToken) =>
        ChangeStatusAsync(tag, earTag => earTag.Resurrect(reason, changedBy), cancellationToken);

    private static async Task<EarTag> FindAsync(IQueryable<EarTag> query, string tag, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);

        var normalised = EarTag.Normalise(tag);

        return await query.SingleOrDefaultAsync(t => t.Tag == normalised, cancellationToken)
            ?? throw new NotFoundException($"Ear tag '{normalised}' was not found.");
    }

    private async Task<EarTagResponse> ChangeStatusAsync(
        string tag,
        Action<EarTag> change,
        CancellationToken cancellationToken)
    {
        var earTag = await FindAsync(dbContext.Set<EarTag>().Include(t => t.Pieces), tag, cancellationToken);

        try
        {
            change(earTag);
        }
        catch (EarTagTransitionException ex)
        {
            throw new ConflictException(ex.Message);
        }

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request changed the tag between our read and write (row version, xmin, no longer matched).
            throw new ConflictException($"Ear tag '{earTag.Tag}' was changed by another request. Read it again and retry.");
        }

        return EarTagResponse.From(earTag);
    }
}
