// <copyright file="CtsIntegrationTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using AWS.Messaging;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Data.Locking;
using Defra.Livestock.Api.Messaging.Events;
using Defra.Livestock.Api.Messaging.Move;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Tests.Messaging;
using Defra.Livestock.Api.Validation;
using Defra.Livestock.Integrations.Cts;
using Defra.Livestock.Integrations.Cts.Data;
using Defra.Livestock.Messaging;
using Defra.Livestock.Messaging.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MoveBundleHandler = Defra.Livestock.Api.Messaging.Move.MoveBundleHandler;
using RegistrationBundleHandler = Defra.Livestock.Api.Messaging.Registration.RegistrationBundleHandler;

/// <summary>
/// Integrations.Cts against the real schema and an in-process CTS fake: what LIS recorded is sent to CTS once, its
/// results are fetched until CTS has answered every row, and the answers are recorded on LIS's records by the API's
/// <see cref="CtsOutcomeRecorder"/>. The events are built by the API's <see cref="CattleEventPublisher"/> from what
/// the bundle handlers stored, as in the deployed service.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CtsIntegrationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Farm = "10/081/1234";

    private readonly RecordingQueue queue = new();
    private readonly MutableTimeProvider clock = new(DateTimeOffset.UtcNow);

    [Fact]
    public async Task Births_AreSentOnce_FetchedUntilCtsHasAnsweredEveryRow_AndRecordedOnTheAnimals()
    {
        // CTS reports "not ready" first, then releases two more rows on each call; it rejects the second animal.
        var births = await RegisterAsync(animals: 3);
        var rejectedTag = births.Births[1].EarTag;
        var cts = new CtsWebFake { RowsReleasedPerPoll = 2, RejectedEarTags = { rejectedTag } };

        await SubmitAsync(cts, births);

        var request = await LoadRequestAsync(births.SubmissionId, CtsRequestKinds.Births);
        Assert.Equal(CtsRequestStatuses.Sent, request.Status);
        Assert.NotNull(request.ReceiptNumber);
        Assert.Equal(births.SubmissionId.ToString(), request.TxnId);
        Assert.DoesNotContain(CtsWebFake.CtsOnlineSecretValue, request.Payload, StringComparison.Ordinal);
        Assert.DoesNotContain(CtsWebFake.CtsOnlineUser, request.Payload, StringComparison.Ordinal);
        Assert.Equal(1, cts.Sends[request.TxnId]);
        Assert.All(await LoadAnimalsAsync(births.SubmissionId), a => Assert.Equal(CtsStatuses.Sent, a.CtsStatus));
        Assert.Equal(request.Id, Assert.Single(queue.Fetches).RequestId);

        await FetchAsync(cts);
        Assert.All(await LoadAnimalsAsync(births.SubmissionId), a => Assert.Equal(CtsStatuses.Sent, a.CtsStatus));
        Assert.Equal(1, (await LoadRequestAsync(births.SubmissionId, CtsRequestKinds.Births)).PollCount);

        await FetchAsync(cts);
        var partly = await LoadAnimalsAsync(births.SubmissionId);
        Assert.Equal(
            [CtsStatuses.Accepted, CtsStatuses.Rejected, CtsStatuses.Sent],
            births.Births.Select(b => partly.Single(a => a.EarTag == b.EarTag).CtsStatus));
        Assert.Equal(CtsRequestStatuses.Sent, (await LoadRequestAsync(births.SubmissionId, CtsRequestKinds.Births)).Status);

        await FetchAsync(cts);
        var animals = await LoadAnimalsAsync(births.SubmissionId);
        Assert.Equal(
            [CtsStatuses.Accepted, CtsStatuses.Rejected, CtsStatuses.Accepted],
            births.Births.Select(b => animals.Single(a => a.EarTag == b.EarTag).CtsStatus));
        var completed = await LoadRequestAsync(births.SubmissionId, CtsRequestKinds.Births);
        Assert.Equal(CtsRequestStatuses.Complete, completed.Status);
        Assert.NotNull(completed.CompletedAt);
        Assert.Empty(queue.Fetches);

        // CTS only adds to LIS's record: every animal stays pending until its passport is issued.
        Assert.All(animals, a => Assert.Equal(AnimalStatuses.Pending, a.Status));
        var error = Assert.Single(animals.Single(a => a.EarTag == rejectedTag).Errors);
        Assert.Equal(ValidationRuleCodes.Ctws014, error.ErrorCode);
        Assert.Equal(ValidationRuleCodes.GetDescription(ValidationRuleCodes.Ctws014), error.ErrorText);
        Assert.Equal(Animal.CtsErrorSource, error.Source);

        // A repeated fetch for a completed request asks CTS nothing.
        await FetchAsync(cts, new FetchCtsResults { RequestId = completed.Id, SubmissionId = births.SubmissionId });
        Assert.Equal(3, cts.ResultPolls[completed.ReceiptNumber!.Value]);
        Assert.Single((await LoadAnimalsAsync(births.SubmissionId)).SelectMany(a => a.Errors));
    }

    [Fact]
    public async Task RedeliveredAndRacingSubmits_StoreAndSendTheRequestOnce()
    {
        var births = await RegisterAsync(animals: 1);
        var cts = new CtsWebFake { Delay = TimeSpan.FromMilliseconds(200) };

        await Task.WhenAll(SubmitAsync(cts, births), SubmitAsync(cts, births));
        await SubmitAsync(cts, births);

        Assert.Equal(1, Assert.Single(cts.Sends).Value);
        await using var db = CreateCtsContext();
        Assert.Equal(1, await db.Requests.CountAsync(r => r.SubmissionId == births.SubmissionId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task WhenCtsRejectsTheRequest_ItFails_AndTheAnimalsCarryTheError()
    {
        var births = await RegisterAsync(animals: 2);
        var cts = new CtsWebFake { Reject = ("CTWS808", "Request rejected - 'data' XML does not conform to the 'data' XSD") };

        await SubmitAsync(cts, births);

        var request = await LoadRequestAsync(births.SubmissionId, CtsRequestKinds.Births);
        Assert.Equal(CtsRequestStatuses.Failed, request.Status);
        Assert.Equal("CTWS808", request.ErrorCode);
        Assert.Null(request.ReceiptNumber);
        Assert.Empty(queue.Fetches);
        Assert.All(await LoadAnimalsAsync(births.SubmissionId), a =>
        {
            Assert.Equal(CtsStatuses.Failed, a.CtsStatus);
            Assert.Equal(AnimalStatuses.Pending, a.Status);
            Assert.Equal("CTWS808", Assert.Single(a.Errors).ErrorCode);
        });
    }

    [Fact]
    public async Task WhenCtsIsUnavailable_TheMessageIsRetried_AndTheRetrySendsTheStoredRequest()
    {
        var births = await RegisterAsync(animals: 1);
        var cts = new CtsWebFake { Unavailable = true };

        await Assert.ThrowsAsync<CtsUnavailableException>(() => SubmitAsync(cts, births));

        var pending = await LoadRequestAsync(births.SubmissionId, CtsRequestKinds.Births);
        Assert.Equal(CtsRequestStatuses.Pending, pending.Status);
        Assert.Equal(CtsStatuses.Pending, Assert.Single(await LoadAnimalsAsync(births.SubmissionId)).CtsStatus);

        cts.Unavailable = false;
        await SubmitAsync(cts, births);

        var sent = await LoadRequestAsync(births.SubmissionId, CtsRequestKinds.Births);
        Assert.Equal(pending.Id, sent.Id);
        Assert.Equal(CtsRequestStatuses.Sent, sent.Status);
        Assert.Equal(CtsStatuses.Sent, Assert.Single(await LoadAnimalsAsync(births.SubmissionId)).CtsStatus);
    }

    [Fact]
    public async Task Moves_AreRecordedOnTheSideOfTheJourneyTheBundleReported()
    {
        var births = await RegisterAsync(animals: 2);
        var moveId = await MoveAsync(Farm, "off", [.. births.Births.Select(b => b.EarTag)]);
        var moves = Assert.IsType<MovesRecorded>(Assert.Single(await EventsAsync(p => p.PublishMovementsAsync(moveId, TestContext.Current.CancellationToken))));
        var rejectedTag = moves.Moves[1].EarTag;
        var cts = new CtsWebFake { RejectedEarTags = { rejectedTag } };

        await SubmitAsync(cts, moves);
        Assert.All(await LoadJourneysAsync(births.SubmissionId, MovementReasons.Move), j => Assert.Equal(CtsStatuses.Sent, j.Journey.OffCtsStatus));
        await FetchAsync(cts);
        await FetchAsync(cts);

        Assert.Contains("MType=\"off\"", Assert.Single(cts.Payloads), StringComparison.Ordinal);
        var journeys = await LoadJourneysAsync(births.SubmissionId, MovementReasons.Move);
        var accepted = journeys.Single(j => j.EarTag != rejectedTag).Journey;
        Assert.Equal(CtsStatuses.Accepted, accepted.OffCtsStatus);
        Assert.Null(accepted.OffCtsError);
        var rejected = journeys.Single(j => j.EarTag == rejectedTag).Journey;
        Assert.Equal(CtsStatuses.Rejected, rejected.OffCtsStatus);
        Assert.Equal("CTWS014: Invalid Breed", rejected.OffCtsError);
        Assert.Equal(MovementSideStatuses.Confirmed, rejected.OffStatus);
        Assert.Equal(CtsRequestStatuses.Complete, (await LoadRequestAsync(moveId, CtsRequestKinds.Moves)).Status);
    }

    [Fact]
    public async Task ADeath_IsSentAsADeathMovementAndRecordedOnTheDeathJourney()
    {
        var births = await RegisterAsync(animals: 1);
        var deathId = await MoveAsync(Farm, "off", [births.Births[0].EarTag], reason: "death");
        var deaths = Assert.IsType<DeathsRecorded>(Assert.Single(await EventsAsync(p => p.PublishMovementsAsync(deathId, TestContext.Current.CancellationToken))));
        var cts = new CtsWebFake();

        await SubmitAsync(cts, deaths);
        await FetchAsync(cts);
        await FetchAsync(cts);

        Assert.Contains("MType=\"death\"", Assert.Single(cts.Payloads), StringComparison.Ordinal);
        var journey = Assert.Single(await LoadJourneysAsync(births.SubmissionId, MovementReasons.Death)).Journey;
        Assert.Equal(CtsStatuses.Accepted, journey.OffCtsStatus);
        Assert.Equal(CtsRequestStatuses.Complete, (await LoadRequestAsync(deathId, CtsRequestKinds.Deaths)).Status);
    }

    [Fact]
    public async Task AReceiptCtsDoesNotRecognise_IsAskedAboutAgain_UntilTheMaxAgeThenTheRequestFails()
    {
        var births = await RegisterAsync(animals: 1);
        await SubmitAsync(new CtsWebFake(), births);

        // Another fake has never issued the receipt, so it answers CTWS002.
        var forgetful = new CtsWebFake();
        await FetchAsync(forgetful);
        Assert.Equal(CtsRequestStatuses.Sent, (await LoadRequestAsync(births.SubmissionId, CtsRequestKinds.Births)).Status);
        Assert.Single(queue.Fetches);

        clock.Advance(TimeSpan.FromHours(25));
        await FetchAsync(forgetful);

        var request = await LoadRequestAsync(births.SubmissionId, CtsRequestKinds.Births);
        Assert.Equal(CtsRequestStatuses.Failed, request.Status);
        Assert.Equal(CtsValidationResults.ReceiptNotFoundExNum, request.ErrorCode);
        Assert.Empty(queue.Fetches);
        var animal = Assert.Single(await LoadAnimalsAsync(births.SubmissionId));
        Assert.Equal(CtsStatuses.Failed, animal.CtsStatus);
        Assert.Equal(CtsValidationResults.ReceiptNotFoundExNum, Assert.Single(animal.Errors).ErrorCode);
    }

    private static SubmitToCts Submit(object cattleEvent) => cattleEvent switch
    {
        BirthsRecorded births => new SubmitToCts { Kind = CtsRequestKinds.Births, Births = births },
        MovesRecorded moves => new SubmitToCts { Kind = CtsRequestKinds.Moves, Moves = moves },
        DeathsRecorded deaths => new SubmitToCts { Kind = CtsRequestKinds.Deaths, Deaths = deaths },
        _ => throw new ArgumentException("Not a cattle event.", nameof(cattleEvent)),
    };

    private CtsDbContext CreateCtsContext() => new(
        new DbContextOptionsBuilder<CtsDbContext>()
            .UseNpgsql(postgres.ConnectionString, npgsql => npgsql.EnableRetryOnFailure())
            .Options);

    private async Task SubmitAsync(CtsWebFake cts, object cattleEvent)
    {
        await using var db = CreateCtsContext();
        await using var lis = postgres.CreateRetryingDbContext();
        var submitter = new CtsSubmitter(
            db,
            cts.CreateClient(),
            queue,
            new CtsOutcomeRecorder(lis, clock, NullLogger<CtsOutcomeRecorder>.Instance),
            clock,
            NullLogger<CtsSubmitter>.Instance);
        await submitter.SubmitAsync(Submit(cattleEvent), TestContext.Current.CancellationToken);
    }

    // Takes the next delayed fetch message off the queue, or uses the given one, and handles it.
    private async Task FetchAsync(CtsWebFake cts, FetchCtsResults? message = null)
    {
        message ??= queue.Take();
        await using var db = CreateCtsContext();
        await using var lis = postgres.CreateRetryingDbContext();
        var fetcher = new CtsResultsFetcher(
            db,
            cts.CreateClient(),
            queue,
            new CtsOutcomeRecorder(lis, clock, NullLogger<CtsOutcomeRecorder>.Instance),
            clock,
            Options.Create(new CtsQueueOptions { UnknownReceiptMaxAgeHours = 24 }),
            NullLogger<CtsResultsFetcher>.Instance);
        await fetcher.FetchAsync(message, TestContext.Current.CancellationToken);
    }

    private async Task<BirthsRecorded> RegisterAsync(int animals)
    {
        var registration = RegistrationBundleHandlerTests.Message(animals);
        await using (var db = postgres.CreateRetryingDbContext())
        {
            await new RegistrationBundleHandler(db, TimeProvider.System, NullLogger<RegistrationBundleHandler>.Instance)
                .HandleAsync(registration, TestContext.Current.CancellationToken);
        }

        return Assert.IsType<BirthsRecorded>(Assert.Single(await EventsAsync(p => p.PublishBirthsAsync(registration.SubmissionId, TestContext.Current.CancellationToken))));
    }

    private async Task<Guid> MoveAsync(string cph, string direction, string[] earTags, string? reason = null)
    {
        var submissionId = Guid.NewGuid();
        await using var db = postgres.CreateRetryingDbContext();
        await new MoveBundleHandler(db, new PostgresAnimalLocker(), TimeProvider.System, NullLogger<MoveBundleHandler>.Instance)
            .HandleAsync(
                new MoveBundleMessage
                {
                    SubmissionId = submissionId,
                    CorrelationId = "corr-cts",
                    AcceptedAt = DateTimeOffset.UtcNow,
                    Bundle = new MoveBundleRequest
                    {
                        ClientReference = "MOV-CTS",
                        Holding = new HoldingRequest { Cph = cph },
                        SubmittedBy = "test",
                        Direction = direction,
                        Reason = reason,
                        Animals = [.. earTags.Select(t => new AnimalMoveRequest { EarTag = t, DateOfMove = new DateOnly(2026, 11, 1) })],
                    },
                },
                TestContext.Current.CancellationToken);
        return submissionId;
    }

    // The events the API's publisher hands to the integrations in the process, with no topic configured.
    private async Task<List<object>> EventsAsync(Func<CattleEventPublisher, Task> publish)
    {
        var subscriber = new CapturingSubscriber();
        await using var db = postgres.CreateDbContext();
        await publish(new CattleEventPublisher(
            db,
            Mock.Of<IMessagePublisher>(),
            [subscriber],
            Options.Create(new AwsMessagingOptions()),
            NullLogger<CattleEventPublisher>.Instance));
        return subscriber.Events;
    }

    private async Task<CtsRequest> LoadRequestAsync(Guid submissionId, string kind)
    {
        await using var db = CreateCtsContext();
        return await db.Requests.SingleAsync(r => r.SubmissionId == submissionId && r.Kind == kind, TestContext.Current.CancellationToken);
    }

    private async Task<List<Animal>> LoadAnimalsAsync(Guid submissionId)
    {
        await using var db = postgres.CreateDbContext();
        return await db.Set<Animal>()
            .Include(a => a.Errors)
            .Where(a => a.Submission!.Reference == submissionId)
            .AsSplitQuery()
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    // The journeys of the animals a registration created, with each animal's ear tag.
    private async Task<List<(string EarTag, Movement Journey)>> LoadJourneysAsync(Guid registrationId, string reason)
    {
        await using var db = postgres.CreateDbContext();
        var rows = await (
                from movement in db.Set<Movement>()
                join animal in db.Set<Animal>() on movement.AnimalId equals animal.Id
                where animal.Submission!.Reference == registrationId && movement.Reason == reason
                select new { animal.EarTag, Movement = movement })
            .ToListAsync(TestContext.Current.CancellationToken);
        return rows.ConvertAll(r => (r.EarTag, r.Movement));
    }

    private sealed class RecordingQueue : ICtsQueue
    {
        private readonly Queue<FetchCtsResults> fetches = new();

        public bool IsConfigured => true;

        public IReadOnlyCollection<FetchCtsResults> Fetches => fetches;

        public FetchCtsResults Take() => fetches.Dequeue();

        public Task SubmitAsync(SubmitToCts message, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task FetchResultsLaterAsync(FetchCtsResults message, CancellationToken cancellationToken)
        {
            lock (fetches)
            {
                fetches.Enqueue(message);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset now = now;

        public void Advance(TimeSpan by) => now += by;

        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class CapturingSubscriber : ICattleEventSubscriber
    {
        public List<object> Events { get; } = [];

        public Task OnBirthsRecordedAsync(BirthsRecorded births, CancellationToken cancellationToken) => Capture(births);

        public Task OnMovesRecordedAsync(MovesRecorded moves, CancellationToken cancellationToken) => Capture(moves);

        public Task OnDeathsRecordedAsync(DeathsRecorded deaths, CancellationToken cancellationToken) => Capture(deaths);

        private Task Capture(object cattleEvent)
        {
            Events.Add(cattleEvent);
            return Task.CompletedTask;
        }
    }
}
