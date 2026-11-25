// <copyright file="EarTagService.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Lis.Api.Services;

using Defra.Database.Postgres;
using Defra.Lis.Api.Interfaces;
using Defra.Lis.Api.Models.Responses;
using Defra.Lis.Core.Exceptions;
using Defra.Lis.Entities;
using Microsoft.EntityFrameworkCore;

public class EarTagService : IEarTagService
{
    private readonly DbContext dbContext;

    public EarTagService(PostgresDbContext dbContext)
        : this((DbContext)dbContext)
    {
    }

    public EarTagService(DbContext dbContext)
    {
        this.dbContext = dbContext;
    }

    public async Task<IReadOnlyList<EarTagResponse>> GetForHoldingAsync(
        string cph,
        string? status,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cph);

        var query = dbContext.Set<EarTag>().AsNoTracking().Where(t => t.Cph == cph);

        if (string.Equals(status?.Trim(), IEarTagService.AvailableFilter, StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(t => t.Status == EarTagStatus.New);
        }
        else if (!string.IsNullOrWhiteSpace(status))
        {
            if (!EarTagStatusCodes.TryParse(status, out var parsed))
            {
                throw new ArgumentException(
                    $"Unknown ear tag status '{status}'. Use '{IEarTagService.AvailableFilter}' or one of: " +
                    string.Join(", ", Enum.GetValues<EarTagStatus>().Select(s => s.ToCode())) + ".",
                    nameof(status));
            }

            query = query.Where(t => t.Status == parsed);
        }

        var tags = await query.OrderBy(t => t.Tag).ToListAsync(cancellationToken);
        return tags.Select(EarTagResponse.From).ToList();
    }

    public async Task<EarTagResponse> GetAsync(string tag, CancellationToken cancellationToken) =>
        EarTagResponse.From(await FindAsync(tag, tracked: false, cancellationToken));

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

    private async Task<EarTagResponse> ChangeStatusAsync(
        string tag,
        Action<EarTag> change,
        CancellationToken cancellationToken)
    {
        var earTag = await FindAsync(tag, tracked: true, cancellationToken);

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

    private async Task<EarTag> FindAsync(string tag, bool tracked, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);

        var normalised = EarTag.Normalise(tag);
        var query = tracked ? dbContext.Set<EarTag>() : dbContext.Set<EarTag>().AsNoTracking();

        return await query.SingleOrDefaultAsync(t => t.Tag == normalised, cancellationToken)
            ?? throw new NotFoundException($"Ear tag '{normalised}' was not found.");
    }
}
