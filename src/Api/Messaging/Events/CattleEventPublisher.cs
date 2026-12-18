// <copyright file="CattleEventPublisher.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Events;

using AWS.Messaging;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Messaging;
using Defra.Livestock.Messaging.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Builds each cattle event from what LIS stored for a submission, publishes it on the message bus, which sends it to
/// the SNS topic in <c>AWS:CattleEventsTopicArn</c>, and hands it to each <see cref="ICattleEventSubscriber"/> in the
/// process (CTS).
/// </summary>
public sealed partial class CattleEventPublisher(
    DbContext dbContext,
    IMessagePublisher messagePublisher,
    IEnumerable<ICattleEventSubscriber> subscribers,
    IOptions<AwsMessagingOptions> options,
    ILogger<CattleEventPublisher> logger)
    : ICattleEventPublisher
{
    private readonly bool topicConfigured = !string.IsNullOrWhiteSpace(options.Value.CattleEventsTopicArn);
    private readonly List<ICattleEventSubscriber> subscribers = [.. subscribers];

    /// <summary>
    /// Initializes a new instance of the <see cref="CattleEventPublisher"/> class with the read-write context, so it
    /// reads what the bundle handler has just written.
    /// </summary>
    /// <param name="dbContext">The read-write Postgres context.</param>
    /// <param name="messagePublisher">The message bus.</param>
    /// <param name="subscribers">The integrations in the process that take each event.</param>
    /// <param name="options">The AWS messaging options.</param>
    /// <param name="logger">The logger.</param>
    public CattleEventPublisher(
        CattleDbContext dbContext,
        IMessagePublisher messagePublisher,
        IEnumerable<ICattleEventSubscriber> subscribers,
        IOptions<AwsMessagingOptions> options,
        ILogger<CattleEventPublisher> logger)
        : this((DbContext)dbContext, messagePublisher, subscribers, options, logger)
    {
    }

    /// <inheritdoc />
    public async Task PublishBirthsAsync(Guid submissionId, CancellationToken cancellationToken = default)
    {
        var submission = await LoadSubmissionAsync(submissionId, cancellationToken);

        // A breed or sex LIS could not match is passed on as the keeper sent it, so CTS still hears of the birth and
        // gives its own answer on it.
        var births = await dbContext.Set<Animal>()
            .AsNoTracking()
            .Where(a => a.SubmissionId == submission.Id)
            .OrderBy(a => a.EarTag)
            .Select(a => new RecordedBirth(
                a.EarTag,
                a.DateBirth,
                a.SexId != Sex.UnknownId ? a.Sex!.Description : a.SubmissionAnimal!.Sex,
                a.Breed != null ? a.Breed.Code : a.SubmissionAnimal!.Breed,
                a.Relationships.Where(r => r.RelationshipTypeId == RelationshipType.GeneticDamId).Select(r => r.RelatedEarTag).FirstOrDefault(),
                a.Relationships.Where(r => r.RelationshipTypeId == RelationshipType.SurrogateDamId).Select(r => r.RelatedEarTag).FirstOrDefault(),
                a.Relationships.Where(r => r.RelationshipTypeId == RelationshipType.SireId).Select(r => r.RelatedEarTag).FirstOrDefault()))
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
        var submission = await LoadSubmissionAsync(submissionId, cancellationToken);
        var id = submission.Id;

        // A move bundle reports one side of each journey: the off side, or the on side.
        var sides = await (
                from movement in dbContext.Set<Movement>().AsNoTracking()
                join animal in dbContext.Set<Animal>().AsNoTracking() on movement.AnimalId equals animal.Id
                where (movement.OffSubmissionId == id || movement.OnSubmissionId == id)
                      && movement.Reason != MovementReasons.Birth
                orderby animal.EarTag
                select new
                {
                    animal.EarTag,
                    IsOff = movement.OffSubmissionId == id,
                    movement.Reason,
                    Date = movement.OffSubmissionId == id ? movement.OffDate : movement.OnDate,
                    animal.DateOfDeath,
                    animal.DeathCph,
                    animal.DeathReason,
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
                    Deaths = [.. deaths.Select(d => new RecordedDeath(d.EarTag, d.DateOfDeath ?? d.Date!.Value, d.DeathCph, d.DeathReason))],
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
        await dbContext.Set<Submission>().AsNoTracking().SingleOrDefaultAsync(s => s.Reference == submissionId, cancellationToken)
        ?? throw new InvalidOperationException($"Submission {submissionId} was not found, so its events cannot be published.");

    private async Task PublishAsync<TEvent>(TEvent cattleEvent, Guid submissionId, int count, CancellationToken cancellationToken)
        where TEvent : class
    {
        if (topicConfigured)
        {
            var response = await messagePublisher.PublishAsync(cattleEvent, cancellationToken);
            LogPublished(typeof(TEvent).Name, submissionId, count, response.MessageId ?? string.Empty);
        }
        else
        {
            LogNotPublished(typeof(TEvent).Name, submissionId);
        }

        foreach (var subscriber in subscribers)
        {
            await (cattleEvent switch
            {
                BirthsRecorded births => subscriber.OnBirthsRecordedAsync(births, cancellationToken),
                MovesRecorded moves => subscriber.OnMovesRecordedAsync(moves, cancellationToken),
                DeathsRecorded deaths => subscriber.OnDeathsRecordedAsync(deaths, cancellationToken),
                _ => throw new InvalidOperationException($"{typeof(TEvent).Name} is not a cattle event."),
            });
        }
    }

    [LoggerMessage(LogLevel.Information, "Published {EventType} for submission {SubmissionId} ({Count} animals). MessageId: {MessageId}")]
    private partial void LogPublished(string eventType, Guid submissionId, int count, string messageId);

    [LoggerMessage(LogLevel.Warning, "{EventType} for submission {SubmissionId} was not published to the topic because AWS:CattleEventsTopicArn is not set")]
    private partial void LogNotPublished(string eventType, Guid submissionId);
}
