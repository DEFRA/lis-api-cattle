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
        published.Count.ShouldBe(3);

        var births = published[0].ShouldBeOfType<BirthsRecorded>();
        births.SubmissionId.ShouldBe(registration.SubmissionId);
        births.Cph.ShouldBe(Farm);
        var birth = births.Births.ShouldHaveSingleItem();
        birth.EarTag.ShouldBe(earTag);
        birth.DateOfBirth.ShouldBe(new DateOnly(2026, 2, 1));
        birth.Breed.ShouldBe("AA");
        birth.GeneticDamEarTag.ShouldNotBeNull();

        var moves = published[1].ShouldBeOfType<MovesRecorded>();
        moves.SubmissionId.ShouldBe(offFarm);
        moves.Cph.ShouldBe(Farm);
        moves.Direction.ShouldBe(MovesRecorded.Off);
        moves.Moves.ShouldHaveSingleItem().ShouldBe(new RecordedMove(earTag, new DateOnly(2026, 11, 1)));

        var deaths = published[2].ShouldBeOfType<DeathsRecorded>();
        deaths.SubmissionId.ShouldBe(death);
        deaths.Cph.ShouldBe(Buyer);
        deaths.Deaths.ShouldHaveSingleItem().ShouldBe(new RecordedDeath(earTag, new DateOnly(2026, 11, 20)));

        // The integrations in the process (CTS) are handed the same events.
        subscriber.Events.ShouldBe(published);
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
        published.Count.ShouldBe(2);
        published[0].ShouldBeOfType<BirthsRecorded>().Births.Count.ShouldBe(2);
        var deaths = published[1].ShouldBeOfType<DeathsRecorded>();
        deaths.SubmissionId.ShouldBe(registration.SubmissionId);
        deaths.Deaths.ShouldHaveSingleItem().ShouldBe(new RecordedDeath(earTag, new DateOnly(2026, 2, 3), "20/123/4567", "stillborn"));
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
        published.ShouldBeEmpty();
        bus.VerifyNoOtherCalls();
        var births = subscriber.Events.ShouldHaveSingleItem().ShouldBeOfType<BirthsRecorded>();
        births.SubmissionId.ShouldBe(registration.SubmissionId);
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
