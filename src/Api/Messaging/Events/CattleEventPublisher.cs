// <copyright file="CattleEventPublisher.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Events;

using AWS.Messaging;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Messaging.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Builds each cattle event from what LIS stored for a submission and publishes it on the message bus, which sends it
/// to the SNS topic in <c>AWS:CattleEventsTopicArn</c>.
/// </summary>
public sealed partial class CattleEventPublisher(
    DbContext dbContext,
    IMessagePublisher messagePublisher,
    IOptions<AwsMessagingOptions> options,
    ILogger<CattleEventPublisher> logger)
    : ICattleEventPublisher
{
    private readonly bool enabled = !string.IsNullOrWhiteSpace(options.Value.CattleEventsTopicArn);

    /// <summary>
    /// Initializes a new instance of the <see cref="CattleEventPublisher"/> class with the read-write context, so it
    /// reads what the bundle handler has just written.
    /// </summary>
    /// <param name="dbContext">The read-write Postgres context.</param>
    /// <param name="messagePublisher">The message bus.</param>
    /// <param name="options">The AWS messaging options.</param>
    /// <param name="logger">The logger.</param>
    public CattleEventPublisher(
        CattleDbContext dbContext,
        IMessagePublisher messagePublisher,
        IOptions<AwsMessagingOptions> options,
        ILogger<CattleEventPublisher> logger)
        : this((DbContext)dbContext, messagePublisher, options, logger)
    {
    }

    /// <inheritdoc />
    public async Task PublishBirthsAsync(Guid submissionId, CancellationToken cancellationToken = default)
    {
        if (!enabled)
        {
            LogNotPublished(submissionId);
            return;
        }

        var submission = await LoadSubmissionAsync(submissionId, cancellationToken);
        var births = await dbContext.Set<Animal>()
            .AsNoTracking()
            .Where(a => a.SubmissionId == submissionId)
            .OrderBy(a => a.EarTag)
            .Select(a => new RecordedBirth(a.EarTag, a.DateBirth, a.Sex, a.Breed, a.DamGeneticEarTag, a.DamSurrogateEarTag, a.SireEarTag))
            .ToListAsync(cancellationToken);

        if (births.Count == 0)
        {
            return;
        }

        await PublishAsync(
            new BirthsRecorded
            {
                SubmissionId = submissionId,
                Cph = submission.CountyParishHolding,
                RecordedAt = submission.CreatedAt,
                Births = births,
            },
            submissionId,
            births.Count,
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task PublishMovementsAsync(Guid submissionId, CancellationToken cancellationToken = default)
    {
        if (!enabled)
        {
            LogNotPublished(submissionId);
            return;
        }

        var submission = await LoadSubmissionAsync(submissionId, cancellationToken);

        // A move bundle reports one side of each journey: the off side, or the on side.
        var sides = await (
                from movement in dbContext.Set<Movement>().AsNoTracking()
                join animal in dbContext.Set<Animal>().AsNoTracking() on movement.AnimalId equals animal.Id
                where movement.OffSubmissionId == submissionId || movement.OnSubmissionId == submissionId
                orderby animal.EarTag
                select new
                {
                    animal.EarTag,
                    IsOff = movement.OffSubmissionId == submissionId,
                    movement.Reason,
                    Date = movement.OffSubmissionId == submissionId ? movement.OffDate : movement.OnDate,
                })
            .ToListAsync(cancellationToken);

        var deaths = sides.Where(s => s.IsOff && s.Reason == MovementReasons.Death && s.Date.HasValue).ToList();
        if (deaths.Count > 0)
        {
            await PublishAsync(
                new DeathsRecorded
                {
                    SubmissionId = submissionId,
                    Cph = submission.CountyParishHolding,
                    RecordedAt = submission.CreatedAt,
                    Deaths = [.. deaths.Select(d => new RecordedDeath(d.EarTag, d.Date!.Value))],
                },
                submissionId,
                deaths.Count,
                cancellationToken);
        }

        var moves = sides.Where(s => !(s.IsOff && s.Reason == MovementReasons.Death) && s.Date.HasValue).ToList();
        if (moves.Count > 0)
        {
            await PublishAsync(
                new MovesRecorded
                {
                    SubmissionId = submissionId,
                    Cph = submission.CountyParishHolding,
                    Direction = moves[0].IsOff ? MovesRecorded.Off : MovesRecorded.On,
                    RecordedAt = submission.CreatedAt,
                    Moves = [.. moves.Select(m => new RecordedMove(m.EarTag, m.Date!.Value))],
                },
                submissionId,
                moves.Count,
                cancellationToken);
        }
    }

    private async Task<Submission> LoadSubmissionAsync(Guid submissionId, CancellationToken cancellationToken) =>
        await dbContext.Set<Submission>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == submissionId, cancellationToken)
        ?? throw new InvalidOperationException($"Submission {submissionId} was not found, so its events cannot be published.");

    private async Task PublishAsync<TEvent>(TEvent cattleEvent, Guid submissionId, int count, CancellationToken cancellationToken)
        where TEvent : class
    {
        var response = await messagePublisher.PublishAsync(cattleEvent, cancellationToken);
        LogPublished(typeof(TEvent).Name, submissionId, count, response.MessageId ?? string.Empty);
    }

    [LoggerMessage(LogLevel.Information, "Published {EventType} for submission {SubmissionId} ({Count} animals). MessageId: {MessageId}")]
    private partial void LogPublished(string eventType, Guid submissionId, int count, string messageId);

    [LoggerMessage(LogLevel.Warning, "Cattle events for submission {SubmissionId} were not published because AWS:CattleEventsTopicArn is not set")]
    private partial void LogNotPublished(Guid submissionId);
}
