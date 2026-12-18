// <copyright file="CattleEventPublisherTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using AWS.Messaging;
using AWS.Messaging.Publishers.SNS;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data.Locking;
using Defra.Livestock.Api.Messaging.Events;
using Defra.Livestock.Api.Messaging.Move;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Tests.Messaging;
using Defra.Livestock.Messaging;
using Defra.Livestock.Messaging.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MoveBundleHandler = Defra.Livestock.Api.Messaging.Move.MoveBundleHandler;
using RegistrationBundleHandler = Defra.Livestock.Api.Messaging.Registration.RegistrationBundleHandler;

/// <summary>
/// The cattle events are built from what LIS stored for each bundle, in Postgres.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CattleEventPublisherTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Farm = "10/081/1234";
    private const string Buyer = "20/202/2020";

    private readonly Mock<IMessagePublisher> bus = new();
    private readonly List<object> published = [];
    private readonly CapturingSubscriber subscriber = new();

    [Fact]
    public async Task ARegisteredCalfMovedOffThenDying_PublishesItsBirthMoveAndDeathAsLisRecordedThem()
    {
        // Arrange
        Arrange();
        var registration = await RegisterAsync();

        var earTag = CtsFormat.EarTag(registration.Bundle.Animals[0].EarTag)!;
        var offFarm = await MoveAsync(Farm, "off", registration.Bundle.Animals[0].EarTag, new DateOnly(2026, 11, 1));
        var death = await MoveAsync(Buyer, "off", registration.Bundle.Animals[0].EarTag, new DateOnly(2026, 11, 20), "death", onFirst: Buyer);

        // Act
        await PublishAsync(p => p.PublishBirthsAsync(registration.SubmissionId, TestContext.Current.CancellationToken));
        await PublishAsync(p => p.PublishMovementsAsync(offFarm, TestContext.Current.CancellationToken));
        await PublishAsync(p => p.PublishMovementsAsync(death, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(3, published.Count);

        var births = Assert.IsType<BirthsRecorded>(published[0]);
        Assert.Equal(registration.SubmissionId, births.SubmissionId);
        Assert.Equal(Farm, births.Cph);
        var birth = Assert.Single(births.Births);
        Assert.Equal(earTag, birth.EarTag);
        Assert.Equal(new DateOnly(2026, 2, 1), birth.DateOfBirth);
        Assert.Equal("AA", birth.Breed);
        Assert.NotNull(birth.GeneticDamEarTag);

        var moves = Assert.IsType<MovesRecorded>(published[1]);
        Assert.Equal(offFarm, moves.SubmissionId);
        Assert.Equal(Farm, moves.Cph);
        Assert.Equal(MovesRecorded.Off, moves.Direction);
        Assert.Equal(new RecordedMove(earTag, new DateOnly(2026, 11, 1)), Assert.Single(moves.Moves));

        var deaths = Assert.IsType<DeathsRecorded>(published[2]);
        Assert.Equal(death, deaths.SubmissionId);
        Assert.Equal(Buyer, deaths.Cph);
        Assert.Equal(new RecordedDeath(earTag, new DateOnly(2026, 11, 20)), Assert.Single(deaths.Deaths));

        // The integrations in the process (CTS) are handed the same events.
        Assert.Equal(published, subscriber.Events);
    }

    [Fact]
    public async Task AnAnimalRegisteredAfterItDied_PublishesItsBirthThenItsDeath_AndNoBirthAsAMove()
    {
        // Arrange
        Arrange();
        var registration = RegistrationBundleHandlerTests.Message(animals: 2);
        registration.Bundle.Animals[0].Death = new DeathRequest { Cph = "20/123/4567", DateOfDeath = new DateOnly(2026, 2, 3), Reason = "stillborn" };
        await using (var db = postgres.CreateRetryingDbContext())
        {
            await new RegistrationBundleHandler(db, TimeProvider.System, NullLogger<RegistrationBundleHandler>.Instance)
                .HandleAsync(registration, TestContext.Current.CancellationToken);
        }

        var earTag = CtsFormat.EarTag(registration.Bundle.Animals[0].EarTag)!;

        // Act
        await PublishAsync(p => p.PublishBirthsAsync(registration.SubmissionId, TestContext.Current.CancellationToken));
        await PublishAsync(p => p.PublishMovementsAsync(registration.SubmissionId, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(2, published.Count);
        Assert.Equal(2, Assert.IsType<BirthsRecorded>(published[0]).Births.Count);
        var deaths = Assert.IsType<DeathsRecorded>(published[1]);
        Assert.Equal(registration.SubmissionId, deaths.SubmissionId);
        Assert.Equal(new RecordedDeath(earTag, new DateOnly(2026, 2, 3), "20/123/4567", "stillborn"), Assert.Single(deaths.Deaths));
    }

    [Fact]
    public async Task WhenTheTopicIsNotConfigured_NothingIsPublished_ButTheSubscribersStillGetTheEvents()
    {
        // Arrange
        Arrange();
        var registration = await RegisterAsync();

        // Act
        await PublishAsync(p => p.PublishBirthsAsync(registration.SubmissionId, TestContext.Current.CancellationToken), topicArn: string.Empty);

        // Assert
        Assert.Empty(published);
        bus.VerifyNoOtherCalls();
        var births = Assert.IsType<BirthsRecorded>(Assert.Single(subscriber.Events));
        Assert.Equal(registration.SubmissionId, births.SubmissionId);
    }

    private async Task<RegistrationBundleMessage> RegisterAsync()
    {
        var registration = RegistrationBundleHandlerTests.Message(animals: 1);
        await using var db = postgres.CreateRetryingDbContext();
        await new RegistrationBundleHandler(db, TimeProvider.System, NullLogger<RegistrationBundleHandler>.Instance)
            .HandleAsync(registration, TestContext.Current.CancellationToken);
        return registration;
    }

    private void Arrange()
    {
        bus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .Callback<object, CancellationToken>((m, _) => published.Add(m))
            .ReturnsAsync(new SNSPublishResponse { MessageId = "m-1" });
    }

    private async Task PublishAsync(Func<CattleEventPublisher, Task> publish, string topicArn = "arn:aws:sns:eu-west-2:000000000000:lis_cattle_events")
    {
        await using var db = postgres.CreateDbContext();
        var publisher = new CattleEventPublisher(
            db,
            bus.Object,
            [subscriber],
            Options.Create(new AwsMessagingOptions { CattleEventsTopicArn = topicArn }),
            NullLogger<CattleEventPublisher>.Instance);
        await publish(publisher);
    }

    // Moves the animal and returns the move bundle's submission ID. With onFirst, the animal is first moved on to that
    // holding, so the off that follows is from there.
    private async Task<Guid> MoveAsync(string cph, string direction, string earTag, DateOnly date, string? reason = null, string? onFirst = null)
    {
        if (onFirst != null)
        {
            await MoveAsync(onFirst, "on", earTag, date.AddDays(-1));
        }

        var submissionId = Guid.NewGuid();
        await using var db = postgres.CreateRetryingDbContext();
        await new MoveBundleHandler(db, new PostgresAnimalLocker(), TimeProvider.System, NullLogger<MoveBundleHandler>.Instance)
            .HandleAsync(
                new MoveBundleMessage
                {
                    SubmissionId = submissionId,
                    CorrelationId = "corr-events",
                    AcceptedAt = DateTimeOffset.UtcNow,
                    Bundle = new MoveBundleRequest
                    {
                        ClientReference = "MOV-EVENTS",
                        Holding = new HoldingRequest { Cph = cph },
                        SubmittedBy = "test",
                        Direction = direction,
                        Reason = reason,
                        Animals = [new AnimalMoveRequest { EarTag = earTag, DateOfMove = date }],
                    },
                },
                TestContext.Current.CancellationToken);
        return submissionId;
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
