// <copyright file="MoveBundleHandlerTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Messaging;

using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Data.Locking;
using Defra.Livestock.Api.Data.Mappings;
using Defra.Livestock.Api.Messaging.Move;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveBundleHandler = Defra.Livestock.Api.Messaging.Move.MoveBundleHandler;

public class MoveBundleHandlerTests
{
    private const string Farm = "10/081/1234";
    private const string Buyer = "20/202/2020";
    private const string Abattoir = "30/303/3030";

    private static readonly DateOnly Born = new(2026, 2, 1);
    private static readonly DateOnly Moved = new(2026, 11, 1);

    private readonly TestDbContext context = new(new DbContextOptionsBuilder<TestDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly FixedTimeProvider clock = new(new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero));
    private readonly InMemoryLocker locker = new();

    [Fact]
    public async Task Off_FromTheHoldingTheAnimalIsOn_StartsAJourneyAndTakesItOffTheHolding()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        var message = Message(Farm, "off", "UK 12 3456 100001");

        var outcome = await Handle(message);

        outcome.ShouldBe(MoveBundleOutcome.Applied);
        var journey = await SingleJourneyAsync(animal.Id);
        journey.Reason.ShouldBe(MovementReasons.Move);
        journey.OffCph.ShouldBe(Farm);
        journey.OffDate.ShouldBe(Moved);
        journey.OffStatus.ShouldBe(MovementSideStatuses.Confirmed);
        journey.OffConfirmedBy.ShouldBe("keeper");
        journey.OffConfirmedAt.ShouldBe(clock.GetUtcNow());
        journey.OffReportedAt.ShouldBe(clock.GetUtcNow());
        journey.OffSubmissionId.ShouldBe(await SubmissionIdAsync(message.SubmissionId));
        journey.OffCtsStatus.ShouldBe(CtsStatuses.Pending);
        journey.OnCph.ShouldBeNull();
        journey.OnStatus.ShouldBeNull();

        var stored = await LoadAnimalAsync(animal.Id);
        stored.CurrentCph.ShouldBeNull();
        stored.CurrentCphSince.ShouldBe(Moved);

        var submission = await LoadSubmissionAsync(message.SubmissionId);
        submission.Type.ShouldBe(SubmissionTypes.Move);
        submission.CountyParishHolding.ShouldBe(Farm);
        submission.Status.ShouldBe(Statuses.Submitted);
        submission.Animals.ShouldHaveSingleItem().Status.ShouldBe(Statuses.Submitted);
    }

    [Fact]
    public async Task Off_FromAHoldingTheAnimalIsNotOn_IsRejected()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Buyer);

        var outcome = await Handle(Message(Farm, "off", "UK 12 3456 100001"));

        outcome.ShouldBe(MoveBundleOutcome.AllRejected);
        await AssertRejectedAsync(MoveRuleCodes.NotOnHolding);
        (await JourneysAsync(animal.Id)).ShouldBeEmpty();
        (await LoadAnimalAsync(animal.Id)).CurrentCph.ShouldBe(Buyer);
    }

    [Theory]
    [InlineData("on")]
    [InlineData("off")]
    public async Task AnAnimalLisDoesNotKnow_IsRejected(string direction)
    {
        var outcome = await Handle(Message(Farm, direction, "UK 12 3456 100001"));

        outcome.ShouldBe(MoveBundleOutcome.AllRejected);
        await AssertRejectedAsync(MoveRuleCodes.AnimalNotFound);
    }

    [Fact]
    public async Task On_BeforeTheSellerReports_ConfirmsTheOnExpectsTheOffAndPutsTheAnimalOnTheHolding()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);

        var outcome = await Handle(Message(Buyer, "on", "UK 12 3456 100001"));

        outcome.ShouldBe(MoveBundleOutcome.Applied);
        var journey = await SingleJourneyAsync(animal.Id);
        journey.OffCph.ShouldBe(Farm);
        journey.OffStatus.ShouldBe(MovementSideStatuses.Expected);
        journey.OffConfirmedBy.ShouldBeNull();
        journey.OffCtsStatus.ShouldBeNull();
        journey.OnCph.ShouldBe(Buyer);
        journey.OnStatus.ShouldBe(MovementSideStatuses.Confirmed);
        journey.OnCtsStatus.ShouldBe(CtsStatuses.Pending);

        var stored = await LoadAnimalAsync(animal.Id);
        stored.CurrentCph.ShouldBe(Buyer);
        stored.CurrentCphSince.ShouldBe(Moved);
    }

    [Fact]
    public async Task Off_AfterTheBuyerReported_ConfirmsTheExpectedOffAndLeavesTheAnimalOnTheBuyersHolding()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await Handle(Message(Buyer, "on", "UK 12 3456 100001"));
        var sellerReport = Message(Farm, "off", "UK 12 3456 100001", date: Moved.AddDays(-1));

        var outcome = await Handle(sellerReport);

        outcome.ShouldBe(MoveBundleOutcome.Applied);
        var journey = await SingleJourneyAsync(animal.Id);
        journey.OffStatus.ShouldBe(MovementSideStatuses.Confirmed);
        journey.OffDate.ShouldBe(Moved.AddDays(-1));
        journey.OffSubmissionId.ShouldBe(await SubmissionIdAsync(sellerReport.SubmissionId));
        journey.OffCtsStatus.ShouldBe(CtsStatuses.Pending);
        journey.OnStatus.ShouldBe(MovementSideStatuses.Confirmed);
        (await LoadAnimalAsync(animal.Id)).CurrentCph.ShouldBe(Buyer);
    }

    [Fact]
    public async Task On_AfterTheSellerReported_CompletesTheJourneyInTransit()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await Handle(Message(Farm, "off", "UK 12 3456 100001"));
        var buyerReport = Message(Buyer, "on", "UK 12 3456 100001", date: Moved.AddDays(1));

        await Handle(buyerReport);

        var journey = await SingleJourneyAsync(animal.Id);
        journey.OffStatus.ShouldBe(MovementSideStatuses.Confirmed);
        journey.OnCph.ShouldBe(Buyer);
        journey.OnDate.ShouldBe(Moved.AddDays(1));
        journey.OnStatus.ShouldBe(MovementSideStatuses.Confirmed);
        journey.OnSubmissionId.ShouldBe(await SubmissionIdAsync(buyerReport.SubmissionId));
        var stored = await LoadAnimalAsync(animal.Id);
        stored.CurrentCph.ShouldBe(Buyer);
        stored.CurrentCphSince.ShouldBe(Moved.AddDays(1));
    }

    [Fact]
    public async Task On_ToTheHoldingTheAnimalIsAlreadyOn_IsRejected()
    {
        await SeedAnimalAsync("UK 12 3456 100001", Farm);

        var outcome = await Handle(Message(Farm, "on", "UK 12 3456 100001"));

        outcome.ShouldBe(MoveBundleOutcome.AllRejected);
        await AssertRejectedAsync(MoveRuleCodes.AlreadyOnHolding);
    }

    [Fact]
    public async Task AMoveReportedLate_IsNotRejected()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);

        var outcome = await Handle(Message(Buyer, "on", "UK 12 3456 100001", date: Born.AddDays(-30)));

        outcome.ShouldBe(MoveBundleOutcome.Applied);
        (await LoadAnimalAsync(animal.Id)).CurrentCph.ShouldBe(Buyer);
    }

    [Fact]
    public async Task Death_MakesTheAnimalAndItsEarTagDeadAndRecordsADeathJourney()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm, issuedTagStatus: EarTagStatus.Used);

        var outcome = await Handle(Message(Farm, "off", "UK 12 3456 100001", reason: "death"));

        outcome.ShouldBe(MoveBundleOutcome.Applied);
        var journey = await SingleJourneyAsync(animal.Id);
        journey.Reason.ShouldBe(MovementReasons.Death);
        journey.OffStatus.ShouldBe(MovementSideStatuses.Confirmed);
        journey.OnStatus.ShouldBeNull();

        var stored = await LoadAnimalAsync(animal.Id);
        stored.IsDead.ShouldBeTrue();
        stored.DateOfDeath.ShouldBe(Moved);
        stored.CurrentCph.ShouldBeNull();

        context.ChangeTracker.Clear();
        var earTag = await context.Set<EarTag>().SingleAsync(TestContext.Current.CancellationToken);
        earTag.Status.ShouldBe(EarTagStatus.Dead);
        earTag.StatusChangedBy.ShouldBe("keeper");
    }

    [Fact]
    public async Task Death_RecordsWhereWhenAndWhyTheAnimalDied_AsTheSubmissionGaveIt()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        var message = Message(Farm, "off", "UK 12 3456 100001", reason: "death");
        message.Bundle.Animals[0].Death = new DeathRequest { Cph = Abattoir, DateOfDeath = Moved.AddDays(-1), Reason = "fallen stock" };

        await Handle(message);

        var stored = await LoadAnimalAsync(animal.Id);
        stored.IsDead.ShouldBeTrue();
        stored.DeathCph.ShouldBe(Abattoir);
        stored.DateOfDeath.ShouldBe(Moved.AddDays(-1));
        stored.DeathReason.ShouldBe("fallen stock");
        (await SingleJourneyAsync(animal.Id)).OffDate.ShouldBe(Moved);
    }

    [Fact]
    public async Task Death_WhenTheAbattoirReportedFirst_ConfirmsTheOffAsADeath()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await Handle(Message(Abattoir, "on", "UK 12 3456 100001"));

        await Handle(Message(Farm, "off", "UK 12 3456 100001", reason: "death"));

        var journey = await SingleJourneyAsync(animal.Id);
        journey.Reason.ShouldBe(MovementReasons.Death);
        journey.OffStatus.ShouldBe(MovementSideStatuses.Confirmed);
        journey.OnStatus.ShouldBe(MovementSideStatuses.Confirmed);
        (await LoadAnimalAsync(animal.Id)).IsDead.ShouldBeTrue();
    }

    [Fact]
    public async Task Off_OfADeadAnimal_IsRejected()
    {
        await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await Handle(Message(Farm, "off", "UK 12 3456 100001", reason: "death"));

        var outcome = await Handle(Message(Farm, "off", "UK 12 3456 100001"));

        outcome.ShouldBe(MoveBundleOutcome.AllRejected);
        var errors = await context.Set<SubmissionAnimalError>().ToListAsync(TestContext.Current.CancellationToken);
        errors.ShouldContain(e => e.ErrorCode == MoveRuleCodes.AnimalDead);
    }

    [Fact]
    public async Task On_OfADeadAnimalWhoseDeathJourneyIsComplete_IsRejected()
    {
        await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await Handle(Message(Farm, "off", "UK 12 3456 100001", reason: "death"));
        await Handle(Message(Abattoir, "on", "UK 12 3456 100001"));

        var outcome = await Handle(Message(Buyer, "on", "UK 12 3456 100001"));

        outcome.ShouldBe(MoveBundleOutcome.AllRejected);
        var errors = await context.Set<SubmissionAnimalError>().ToListAsync(TestContext.Current.CancellationToken);
        errors.ShouldContain(e => e.ErrorCode == MoveRuleCodes.AnimalDead);
    }

    [Fact]
    public async Task On_ByTheAbattoir_CompletesTheDeadAnimalsDeathJourney()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await Handle(Message(Farm, "off", "UK 12 3456 100001", reason: "death"));

        var outcome = await Handle(Message(Abattoir, "on", "UK 12 3456 100001"));

        outcome.ShouldBe(MoveBundleOutcome.Applied);
        var journey = await SingleJourneyAsync(animal.Id);
        journey.OnCph.ShouldBe(Abattoir);
        journey.OnStatus.ShouldBe(MovementSideStatuses.Confirmed);
        var stored = await LoadAnimalAsync(animal.Id);
        stored.IsDead.ShouldBeTrue();
        stored.CurrentCph.ShouldBeNull();
    }

    [Fact]
    public async Task ABundle_AppliesOnlyTheAnimalsLisAccepts_AndRejectsARepeatedEarTag()
    {
        await SeedAnimalAsync("UK 12 3456 100001", Farm);
        await SeedAnimalAsync("UK 12 3456 100002", Buyer);
        var message = Message(Farm, "off", "UK 12 3456 100001", "UK 12 3456 100002", "UK 12 3456 100001");

        var outcome = await Handle(message);

        outcome.ShouldBe(MoveBundleOutcome.Applied);
        var submission = await LoadSubmissionAsync(message.SubmissionId);
        submission.Animals.Count.ShouldBe(3);
        submission.Animals.Where(a => a.Status == Statuses.Submitted).ShouldHaveSingleItem();
        submission.Animals.Where(a => a.Errors.Any(e => e.ErrorCode == MoveRuleCodes.NotOnHolding)).ShouldHaveSingleItem();
        submission.Animals.Where(a => a.Errors.Any(e => e.ErrorCode == ValidationRuleCodes.Ctws204)).ShouldHaveSingleItem();
        submission.Status.ShouldBe(Statuses.Submitted);
    }

    [Fact]
    public async Task ARedeliveredMessage_IsNotAppliedTwice()
    {
        var animal = await SeedAnimalAsync("UK 12 3456 100001", Farm);
        var message = Message(Farm, "off", "UK 12 3456 100001");
        await Handle(message);

        var outcome = await Handle(message);

        outcome.ShouldBe(MoveBundleOutcome.AlreadyApplied);
        (await JourneysAsync(animal.Id)).ShouldHaveSingleItem();
        (await context.Set<Submission>().CountAsync(s => s.Type == SubmissionTypes.Move, TestContext.Current.CancellationToken)).ShouldBe(1);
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
        new MoveBundleHandler(context, locker, clock, NullLogger<MoveBundleHandler>.Instance)
            .HandleAsync(message, TestContext.Current.CancellationToken);

    /// <summary>
    /// An animal LIS registered on <paramref name="cph"/>, as the registration handler leaves it: with its identity
    /// linked to the issued tag when <paramref name="issuedTagStatus"/> is given.
    /// </summary>
    private async Task<Animal> SeedAnimalAsync(string earTag, string cph, EarTagStatus? issuedTagStatus = null)
    {
        var registration = new Submission("REG", cph, "registrar");
        var item = registration.AddAnimal(earTag, dateBirth: Born);
        var issuedTag = issuedTagStatus is { } status ? new EarTag(EarTag.Normalise(earTag), Farm, status) : null;
        var animal = new Animal(item, CtsFormat.EarTag(earTag)!, issuedTag: issuedTag);
        animal.PlaceOnHolding(cph, Born, clock.GetUtcNow());
        context.AddRange(registration, animal, Movement.Birth(animal, cph, Born, registration, "registrar", clock.GetUtcNow()));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        context.ChangeTracker.Clear();
        return animal;
    }

    private async Task<List<Movement>> JourneysAsync(long animalId)
    {
        context.ChangeTracker.Clear();
        return await context.Set<Movement>()
            .Where(m => m.AnimalId == animalId && m.Reason != MovementReasons.Birth)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    private async Task<Movement> SingleJourneyAsync(long animalId) => (await JourneysAsync(animalId)).ShouldHaveSingleItem();

    private async Task<Animal> LoadAnimalAsync(long id)
    {
        context.ChangeTracker.Clear();
        return await context.Set<Animal>().SingleAsync(a => a.Id == id, TestContext.Current.CancellationToken);
    }

    private async Task<Submission> LoadSubmissionAsync(Guid id)
    {
        context.ChangeTracker.Clear();
        return await context.Set<Submission>()
            .Include(s => s.Animals).ThenInclude(a => a.Errors)
            .SingleAsync(s => s.Reference == id, TestContext.Current.CancellationToken);
    }

    private async Task<long> SubmissionIdAsync(Guid reference) => (await LoadSubmissionAsync(reference)).Id;

    private async Task AssertRejectedAsync(string code)
    {
        var submission = await context.Set<Submission>()
            .Include(s => s.Animals).ThenInclude(a => a.Errors)
            .SingleAsync(s => s.Type == SubmissionTypes.Move, TestContext.Current.CancellationToken);
        var item = submission.Animals.ShouldHaveSingleItem();
        item.Status.ShouldBe(Statuses.Error);
        item.Errors.ShouldHaveSingleItem().ErrorCode.ShouldBe(code);
        submission.Status.ShouldBe(Statuses.Error);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class InMemoryLocker : IAnimalLocker, IAnimalLock
    {
        public Task<IAnimalLock> LockAsync(DbContext dbContext, IReadOnlyCollection<string> earTags, CancellationToken cancellationToken = default) =>
            Task.FromResult<IAnimalLock>(this);

        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
    {
        // The real mappings, on the in-memory provider, which assigns the IDs a Postgres identity column would.
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyCattleMappings();
    }
}
