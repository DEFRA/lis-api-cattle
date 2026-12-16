// <copyright file="MoveBundleHandlerTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Messaging;

using System.Xml.Linq;
using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Data.Locking;
using Defra.Livestock.Api.Data.Mappings;
using Defra.Livestock.Api.Messaging.Move;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Validation;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MoveBundleHandler = Defra.Livestock.Api.Messaging.Move.MoveBundleHandler;

public class MoveBundleHandlerTests
{
    private const string Farm = "10/081/1234";
    private const string Buyer = "20/202/2020";
    private const string Abattoir = "30/303/3030";

    private static readonly DateOnly Born = new(2026, 2, 1);
    private static readonly DateOnly Moved = new(2026, 11, 1);

    private readonly TestDbContext context = new(new DbContextOptionsBuilder<TestDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Mock<ICtsWebClient> cts = new();
    private readonly FixedTimeProvider clock = new(new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero));
    private readonly InMemoryLocker locker = new();
    private readonly List<string> sentPayloads = [];

    public MoveBundleHandlerTests()
    {
        cts.Setup(c => c.SubmitAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((_, payload, _) => sentPayloads.Add(payload))
            .ReturnsAsync(CtsSubmitResult.Accepted(123456));
    }

    [Fact]
    public async Task Off_FromTheHoldingTheAnimalIsOn_StartsAJourneyTakesItOffTheHoldingAndSendsIt()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        var message = Message(Farm, "off", "UK 12 3456 100001");

        var outcome = await Handle(message);

        Assert.Equal(MoveBundleOutcome.Sent, outcome);
        var journey = await SingleJourneyAsync(animal.Id);
        Assert.Equal(MovementReasons.Move, journey.Reason);
        Assert.Equal(Farm, journey.OffCph);
        Assert.Equal(Moved, journey.OffDate);
        Assert.Equal(MovementSideStatuses.Confirmed, journey.OffStatus);
        Assert.Equal("keeper", journey.OffConfirmedBy);
        Assert.Equal(clock.GetUtcNow(), journey.OffConfirmedAt);
        Assert.Equal(clock.GetUtcNow(), journey.OffReportedAt);
        Assert.Equal(message.SubmissionId, journey.OffSubmissionId);
        Assert.Equal(MovementCtsStatuses.Sent, journey.OffCtsStatus);
        Assert.Null(journey.OnCph);
        Assert.Null(journey.OnStatus);

        var stored = await LoadAnimalAsync(animal.Id);
        Assert.Null(stored.CurrentCph);
        Assert.Equal(Moved, stored.CurrentCphSince);

        var submission = await LoadSubmissionAsync(message.SubmissionId);
        Assert.Equal(SubmissionTypes.Move, submission.Type);
        Assert.Equal(Farm, submission.CountyParishHolding);
        Assert.Equal(123456, submission.CtsReceiptNumber);
        Assert.Equal(Statuses.Submitted, Assert.Single(submission.Animals).Status);

        var mov = Assert.Single(XElement.Parse(Assert.Single(sentPayloads)).Descendants(CtsMovementRequestBuilder.Namespace + "Mov"));
        Assert.Equal("off", mov.Attribute("MType")?.Value);
        Assert.Equal("UK123456100001", mov.Attribute("Etg")?.Value);
        Assert.True(locker.Committed);
    }

    [Fact]
    public async Task Off_FromAHoldingTheAnimalIsNotOn_IsRejectedAndNothingIsSent()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Buyer);

        var outcome = await Handle(Message(Farm, "off", "UK 12 3456 100001"));

        Assert.Equal(MoveBundleOutcome.NothingToSend, outcome);
        await AssertRejectedAsync(MoveRuleCodes.NotOnHolding);
        Assert.Empty(await JourneysAsync(animal.Id));
        Assert.Equal(Buyer, (await LoadAnimalAsync(animal.Id)).CurrentCph);
        cts.Verify(c => c.SubmitAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("on")]
    [InlineData("off")]
    public async Task AnAnimalLisDoesNotKnow_IsRejected(string direction)
    {
        var outcome = await Handle(Message(Farm, direction, "UK 12 3456 100001"));

        Assert.Equal(MoveBundleOutcome.NothingToSend, outcome);
        await AssertRejectedAsync(MoveRuleCodes.AnimalNotFound);
    }

    [Fact]
    public async Task On_BeforeTheSellerReports_ConfirmsTheOnExpectsTheOffAndPutsTheAnimalOnTheHolding()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);

        var outcome = await Handle(Message(Buyer, "on", "UK 12 3456 100001"));

        Assert.Equal(MoveBundleOutcome.Sent, outcome);
        var journey = await SingleJourneyAsync(animal.Id);
        Assert.Equal(Farm, journey.OffCph);
        Assert.Equal(MovementSideStatuses.Expected, journey.OffStatus);
        Assert.Null(journey.OffConfirmedBy);
        Assert.Null(journey.OffCtsStatus);
        Assert.Equal(Buyer, journey.OnCph);
        Assert.Equal(MovementSideStatuses.Confirmed, journey.OnStatus);
        Assert.Equal(MovementCtsStatuses.Sent, journey.OnCtsStatus);

        var stored = await LoadAnimalAsync(animal.Id);
        Assert.Equal(Buyer, stored.CurrentCph);
        Assert.Equal(Moved, stored.CurrentCphSince);
    }

    [Fact]
    public async Task Off_AfterTheBuyerReported_ConfirmsTheExpectedOffAndLeavesTheAnimalOnTheBuyersHolding()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await Handle(Message(Buyer, "on", "UK 12 3456 100001"));
        var sellerReport = Message(Farm, "off", "UK 12 3456 100001", date: Moved.AddDays(-1));

        var outcome = await Handle(sellerReport);

        Assert.Equal(MoveBundleOutcome.Sent, outcome);
        var journey = await SingleJourneyAsync(animal.Id);
        Assert.Equal(MovementSideStatuses.Confirmed, journey.OffStatus);
        Assert.Equal(Moved.AddDays(-1), journey.OffDate);
        Assert.Equal(sellerReport.SubmissionId, journey.OffSubmissionId);
        Assert.Equal(MovementCtsStatuses.Sent, journey.OffCtsStatus);
        Assert.Equal(MovementSideStatuses.Confirmed, journey.OnStatus);
        Assert.Equal(Buyer, (await LoadAnimalAsync(animal.Id)).CurrentCph);
    }

    [Fact]
    public async Task On_AfterTheSellerReported_CompletesTheJourneyInTransit()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await Handle(Message(Farm, "off", "UK 12 3456 100001"));
        var buyerReport = Message(Buyer, "on", "UK 12 3456 100001", date: Moved.AddDays(1));

        await Handle(buyerReport);

        var journey = await SingleJourneyAsync(animal.Id);
        Assert.Equal(MovementSideStatuses.Confirmed, journey.OffStatus);
        Assert.Equal(Buyer, journey.OnCph);
        Assert.Equal(Moved.AddDays(1), journey.OnDate);
        Assert.Equal(MovementSideStatuses.Confirmed, journey.OnStatus);
        Assert.Equal(buyerReport.SubmissionId, journey.OnSubmissionId);
        var stored = await LoadAnimalAsync(animal.Id);
        Assert.Equal(Buyer, stored.CurrentCph);
        Assert.Equal(Moved.AddDays(1), stored.CurrentCphSince);
    }

    [Fact]
    public async Task On_ToTheHoldingTheAnimalIsAlreadyOn_IsRejected()
    {
        await SeedAnimalAsync("UK 12 3456 100001", Farm);

        var outcome = await Handle(Message(Farm, "on", "UK 12 3456 100001"));

        Assert.Equal(MoveBundleOutcome.NothingToSend, outcome);
        await AssertRejectedAsync(MoveRuleCodes.AlreadyOnHolding);
    }

    [Fact]
    public async Task AMoveReportedLate_IsNotRejected()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);

        var outcome = await Handle(Message(Buyer, "on", "UK 12 3456 100001", date: Born.AddDays(-30)));

        Assert.Equal(MoveBundleOutcome.Sent, outcome);
        Assert.Equal(Buyer, (await LoadAnimalAsync(animal.Id)).CurrentCph);
    }

    [Fact]
    public async Task Death_MakesTheAnimalAndItsEarTagDeadAndRecordsADeathJourney()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await SeedEarTagAsync("UK123456100001", EarTagStatus.Used);

        var outcome = await Handle(Message(Farm, "off", "UK 12 3456 100001", reason: "death"));

        Assert.Equal(MoveBundleOutcome.Sent, outcome);
        var journey = await SingleJourneyAsync(animal.Id);
        Assert.Equal(MovementReasons.Death, journey.Reason);
        Assert.Equal(MovementSideStatuses.Confirmed, journey.OffStatus);
        Assert.Null(journey.OnStatus);

        var stored = await LoadAnimalAsync(animal.Id);
        Assert.Equal(AnimalStatuses.Dead, stored.Status);
        Assert.Equal(Moved, stored.DateOfDeath);
        Assert.Null(stored.CurrentCph);

        context.ChangeTracker.Clear();
        var earTag = await context.Set<EarTag>().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(EarTagStatus.Dead, earTag.Status);
        Assert.Equal("keeper", earTag.StatusChangedBy);
    }

    [Fact]
    public async Task Death_WhenTheAbattoirReportedFirst_ConfirmsTheOffAsADeath()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await Handle(Message(Abattoir, "on", "UK 12 3456 100001"));

        await Handle(Message(Farm, "off", "UK 12 3456 100001", reason: "death"));

        var journey = await SingleJourneyAsync(animal.Id);
        Assert.Equal(MovementReasons.Death, journey.Reason);
        Assert.Equal(MovementSideStatuses.Confirmed, journey.OffStatus);
        Assert.Equal(MovementSideStatuses.Confirmed, journey.OnStatus);
        Assert.Equal(AnimalStatuses.Dead, (await LoadAnimalAsync(animal.Id)).Status);
    }

    [Fact]
    public async Task Off_OfADeadAnimal_IsRejected()
    {
        await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await Handle(Message(Farm, "off", "UK 12 3456 100001", reason: "death"));

        var outcome = await Handle(Message(Farm, "off", "UK 12 3456 100001"));

        Assert.Equal(MoveBundleOutcome.NothingToSend, outcome);
        var errors = await context.Set<SubmissionAnimalError>().ToListAsync(TestContext.Current.CancellationToken);
        Assert.Contains(errors, e => e.ErrorCode == MoveRuleCodes.AnimalDead);
    }

    [Fact]
    public async Task On_OfADeadAnimalWhoseDeathJourneyIsComplete_IsRejected()
    {
        await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await Handle(Message(Farm, "off", "UK 12 3456 100001", reason: "death"));
        await Handle(Message(Abattoir, "on", "UK 12 3456 100001"));

        var outcome = await Handle(Message(Buyer, "on", "UK 12 3456 100001"));

        Assert.Equal(MoveBundleOutcome.NothingToSend, outcome);
        var errors = await context.Set<SubmissionAnimalError>().ToListAsync(TestContext.Current.CancellationToken);
        Assert.Contains(errors, e => e.ErrorCode == MoveRuleCodes.AnimalDead);
    }

    [Fact]
    public async Task On_ByTheAbattoir_CompletesTheDeadAnimalsDeathJourney()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await Handle(Message(Farm, "off", "UK 12 3456 100001", reason: "death"));

        var outcome = await Handle(Message(Abattoir, "on", "UK 12 3456 100001"));

        Assert.Equal(MoveBundleOutcome.Sent, outcome);
        var journey = await SingleJourneyAsync(animal.Id);
        Assert.Equal(Abattoir, journey.OnCph);
        Assert.Equal(MovementSideStatuses.Confirmed, journey.OnStatus);
        var stored = await LoadAnimalAsync(animal.Id);
        Assert.Equal(AnimalStatuses.Dead, stored.Status);
        Assert.Null(stored.CurrentCph);
    }

    [Fact]
    public async Task ABundle_SendsOnlyTheAnimalsLisAccepted_AndRejectsARepeatedEarTag()
    {
        await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await SeedAnimalAsync("UK 12 3456 100002", Buyer);
        var message = Message(Farm, "off", "UK 12 3456 100001", "UK 12 3456 100002", "UK 12 3456 100001");

        var outcome = await Handle(message);

        Assert.Equal(MoveBundleOutcome.Sent, outcome);
        var submission = await LoadSubmissionAsync(message.SubmissionId);
        Assert.Equal(3, submission.Animals.Count);
        Assert.Single(submission.Animals, a => a.Status == Statuses.Submitted);
        Assert.Single(submission.Animals, a => a.Errors.Any(e => e.ErrorCode == MoveRuleCodes.NotOnHolding));
        Assert.Single(submission.Animals, a => a.Errors.Any(e => e.ErrorCode == ValidationRuleCodes.Ctws204));

        var mov = Assert.Single(XElement.Parse(Assert.Single(sentPayloads)).Descendants(CtsMovementRequestBuilder.Namespace + "Mov"));
        Assert.Equal("UK123456100001", mov.Attribute("Etg")?.Value);
        Assert.Equal(submission.CtsRequest!.Payload, sentPayloads[0]);
    }

    [Fact]
    public async Task ARedeliveredMessage_IsNotAppliedOrSentTwice()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        var message = Message(Farm, "off", "UK 12 3456 100001");
        await Handle(message);

        var outcome = await Handle(message);

        Assert.Equal(MoveBundleOutcome.AlreadyHandled, outcome);
        Assert.Single(await JourneysAsync(animal.Id));
        Assert.Equal(1, await context.Set<Submission>().CountAsync(s => s.Type == SubmissionTypes.Move, TestContext.Current.CancellationToken));
        cts.Verify(c => c.SubmitAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task WhenCtsRejectsTheRequest_TheMovesStandInLisWithTheirCtsStateFailed()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        RespondWith(CtsSubmitResult.Failed("CTWS808", "Request rejected (invalid XML)", isTransient: false));
        var message = Message(Farm, "off", "UK 12 3456 100001");

        var outcome = await Handle(message);

        Assert.Equal(MoveBundleOutcome.Rejected, outcome);
        var journey = await SingleJourneyAsync(animal.Id);
        Assert.Equal(MovementSideStatuses.Confirmed, journey.OffStatus);
        Assert.Equal(MovementCtsStatuses.Failed, journey.OffCtsStatus);
        Assert.Equal("CTWS808: Request rejected (invalid XML)", journey.OffCtsError);
        Assert.Null((await LoadAnimalAsync(animal.Id)).CurrentCph);
        var submission = await LoadSubmissionAsync(message.SubmissionId);
        Assert.Equal(Statuses.Error, submission.Status);
        Assert.Equal("CTWS808", submission.ErrorCode);
    }

    [Fact]
    public async Task WhenCtsAlreadyHasTheTransaction_ReturnsAlreadySubmittedForReconciliation()
    {
        await SeedAnimalAsync("UK 12 3456 100001", Farm);
        RespondWith(CtsSubmitResult.Failed(CtsSubmitResult.AlreadySubmittedExNum, "Request rejected (submitted already)", isTransient: false));

        var outcome = await Handle(Message(Farm, "off", "UK 12 3456 100001"));

        Assert.Equal(MoveBundleOutcome.AlreadySubmitted, outcome);
    }

    [Fact]
    public async Task WhenCtsIsUnavailable_ThrowsSoTheMessageIsRetried_AndTheRetrySendsTheStoredRequestOnce()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        RespondWith(CtsSubmitResult.Failed(CtsSubmitResult.UnavailableCode, "timeout", isTransient: true));
        var message = Message(Farm, "off", "UK 12 3456 100001");

        await Assert.ThrowsAsync<ServiceUnavailableException>(() => Handle(message));

        Assert.False(locker.Committed);
        var journey = await SingleJourneyAsync(animal.Id);
        Assert.Equal(MovementCtsStatuses.Pending, journey.OffCtsStatus);

        RespondWith(CtsSubmitResult.Accepted(42));
        var outcome = await Handle(message);

        Assert.Equal(MoveBundleOutcome.Sent, outcome);
        Assert.Single(await JourneysAsync(animal.Id));
        Assert.Equal(MovementCtsStatuses.Sent, (await SingleJourneyAsync(animal.Id)).OffCtsStatus);
        Assert.Equal(42, (await LoadSubmissionAsync(message.SubmissionId)).CtsReceiptNumber);
    }

    /// <summary>A valid one-animal off bundle, for tests of the queue around the handler.</summary>
    /// <returns>The message.</returns>
    internal static MoveBundleMessage Message() => Message(Farm, "off", "UK 12 3456 100003");

    private static MoveBundleMessage Message(string cph, string direction, params string[] earTags) =>
        Build(cph, direction, Moved, null, earTags);

    private static MoveBundleMessage Message(string cph, string direction, string earTag, DateOnly? date = null, string? reason = null) =>
        Build(cph, direction, date ?? Moved, reason, [earTag]);

    private static MoveBundleMessage Build(string cph, string direction, DateOnly date, string? reason, string[] earTags) => new()
    {
        SubmissionId = Guid.NewGuid(),
        CorrelationId = "corr-1061",
        AcceptedAt = DateTimeOffset.UtcNow,
        Bundle = new MoveBundleRequest
        {
            ClientReference = "MOV-1061",
            Holding = new HoldingRequest { Cph = cph },
            SubmittedBy = "keeper",
            Direction = direction,
            Reason = reason,
            Animals = earTags.Select(t => new AnimalMoveRequest { EarTag = t, DateOfMove = date }).ToList(),
        },
    };

    private Task<MoveBundleOutcome> Handle(MoveBundleMessage message) =>
        new MoveBundleHandler(context, locker, locker, cts.Object, clock, NullLogger<MoveBundleHandler>.Instance)
            .HandleAsync(message, TestContext.Current.CancellationToken);

    private void RespondWith(CtsSubmitResult result)
    {
        cts.Reset();
        cts.Setup(c => c.SubmitAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((_, payload, _) => sentPayloads.Add(payload))
            .ReturnsAsync(result);
    }

    /// <summary>
    /// An animal LIS registered on <paramref name="cph"/>, as the registration handler leaves it.
    /// </summary>
    private async Task<Animal> SeedAnimalAsync(string earTag, string cph)
    {
        var registration = new Submission("REG", cph, "registrar");
        var item = registration.AddAnimal(earTag, dateBirth: Born);
        var animal = new Animal(item, CtsFormat.EarTag(earTag)!);
        animal.PlaceOnHolding(cph, Born, clock.GetUtcNow());
        context.AddRange(registration, animal, Movement.Birth(animal.Id, cph, Born, registration.Id, "registrar", clock.GetUtcNow()));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        context.ChangeTracker.Clear();
        return animal;
    }

    private async Task SeedEarTagAsync(string tag, EarTagStatus status)
    {
        context.Add(new EarTag(tag, Farm, status));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        context.ChangeTracker.Clear();
    }

    private async Task<List<Movement>> JourneysAsync(Guid animalId)
    {
        context.ChangeTracker.Clear();
        return await context.Set<Movement>()
            .Where(m => m.AnimalId == animalId && m.Reason != MovementReasons.Birth)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    private async Task<Movement> SingleJourneyAsync(Guid animalId) => Assert.Single(await JourneysAsync(animalId));

    private async Task<Animal> LoadAnimalAsync(Guid id)
    {
        context.ChangeTracker.Clear();
        return await context.Set<Animal>().SingleAsync(a => a.Id == id, TestContext.Current.CancellationToken);
    }

    private async Task<Submission> LoadSubmissionAsync(Guid id)
    {
        context.ChangeTracker.Clear();
        return await context.Set<Submission>()
            .Include(s => s.Animals).ThenInclude(a => a.Errors)
            .Include(s => s.CtsRequest)
            .SingleAsync(s => s.Id == id, TestContext.Current.CancellationToken);
    }

    private async Task AssertRejectedAsync(string code)
    {
        var submission = await context.Set<Submission>()
            .Include(s => s.Animals).ThenInclude(a => a.Errors)
            .SingleAsync(s => s.Type == SubmissionTypes.Move, TestContext.Current.CancellationToken);
        var item = Assert.Single(submission.Animals);
        Assert.Equal(Statuses.Error, item.Status);
        Assert.Equal(code, Assert.Single(item.Errors).ErrorCode);
        Assert.Equal(Statuses.Error, submission.Status);
        Assert.Null(submission.CtsRequest);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class InMemoryLocker : ISubmissionLocker, ISubmissionLock, IAnimalLocker, IAnimalLock
    {
        private DbContext? dbContext;
        private Guid submissionId;

        public bool Found => dbContext!.Set<Submission>().Any(s => s.Id == submissionId);

        public bool Committed { get; private set; }

        public Task<ISubmissionLock> LockAsync(DbContext dbContext, Guid submissionId, CancellationToken cancellationToken = default)
        {
            this.dbContext = dbContext;
            this.submissionId = submissionId;
            Committed = false;
            return Task.FromResult<ISubmissionLock>(this);
        }

        public Task<IAnimalLock> LockAsync(DbContext dbContext, IReadOnlyCollection<string> earTags, CancellationToken cancellationToken = default) =>
            Task.FromResult<IAnimalLock>(this);

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            Committed = true;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyConfiguration(new EarTagConfiguration());

            modelBuilder.Entity<Submission>(builder =>
            {
                builder.HasKey(e => e.Id);
                builder.Property(e => e.Id).ValueGeneratedNever();
                builder.Ignore(e => e.HasCtsOutcome);
                builder.HasMany(e => e.Animals).WithOne(a => a.Submission).HasForeignKey(a => a.SubmissionId);
                builder.HasOne(e => e.CtsRequest).WithOne(r => r.Submission).HasForeignKey<CtsRequest>(r => r.SubmissionId);
            });

            modelBuilder.Entity<SubmissionAnimal>(builder =>
            {
                builder.HasKey(e => e.Id);
                builder.Property(e => e.Id).ValueGeneratedNever();
                builder.HasMany(e => e.Errors).WithOne(a => a.Animal).HasForeignKey(a => a.AnimalId);
            });

            modelBuilder.Entity<SubmissionAnimalError>(builder => builder.HasKey(e => e.Id));
            modelBuilder.Entity<CtsRequest>(builder =>
            {
                builder.HasKey(e => e.Id);
                builder.Property(e => e.Id).ValueGeneratedNever();
            });

            modelBuilder.Entity<Animal>(builder =>
            {
                builder.HasKey(e => e.Id);
                builder.Property(e => e.Id).ValueGeneratedNever();
                builder.HasMany(e => e.Errors).WithOne().HasForeignKey(e => e.AnimalId);
            });

            modelBuilder.Entity<AnimalError>(builder =>
            {
                builder.HasKey(e => e.Id);
                builder.Property(e => e.Id).ValueGeneratedNever();
            });

            modelBuilder.Entity<Movement>(builder =>
            {
                builder.HasKey(e => e.Id);
                builder.Property(e => e.Id).ValueGeneratedNever();
            });
        }
    }
}
