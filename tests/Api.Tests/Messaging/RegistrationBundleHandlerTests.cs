// <copyright file="RegistrationBundleHandlerTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Messaging;

using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Data.Mappings;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RegistrationBundleHandler = Defra.Livestock.Api.Messaging.Registration.RegistrationBundleHandler;

public class RegistrationBundleHandlerTests
{
    private readonly TestDbContext context;
    private readonly FixedTimeProvider clock = new(DateTimeOffset.Parse("2026-11-16T09:30:00Z", System.Globalization.CultureInfo.InvariantCulture));

    public RegistrationBundleHandlerTests()
    {
        context = new TestDbContext(new DbContextOptionsBuilder<TestDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        // The breed the test bundles use (cattle.breed is loaded by the changelog in a real database).
        context.Add(new Breed(1, "AA", "Aberdeen Angus"));
        context.SaveChanges();
        context.ChangeTracker.Clear();
    }

    [Fact]
    public async Task HandleAsync_StoresTheBundleAsSubmitted()
    {
        var message = Message(animals: 2);

        var outcome = await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        outcome.ShouldBe(RegistrationBundleOutcome.Stored);
        var stored = await LoadAsync(message.SubmissionId);
        stored.Status.ShouldBe(Statuses.Submitted);
        stored.CorrelationId.ShouldBe("corr-925");
        stored.ClientReference.ShouldBe("REG-925");
        stored.CountyParishHolding.ShouldBe("10/081/1234");
        stored.Animals.Count.ShouldBe(2);
        stored.Animals.ShouldAllBe(a => a.Status == Statuses.Submitted);
        stored.ErrorCode.ShouldBeNull();
    }

    [Fact]
    public async Task HandleAsync_WhenTheMessageIsRedelivered_DoesNotStoreASecondTime()
    {
        var message = Message();
        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        var outcome = await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        outcome.ShouldBe(RegistrationBundleOutcome.AlreadyStored);
        (await context.Set<Submission>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_WhenLisTurnsDownEveryAnimal_MarksTheBundleAsErrored()
    {
        var first = Message(animals: 1);
        await CreateHandler().HandleAsync(first, TestContext.Current.CancellationToken);
        var second = Message(animals: 1);
        second.Bundle.Animals[0].EarTag = first.Bundle.Animals[0].EarTag;

        var outcome = await CreateHandler().HandleAsync(second, TestContext.Current.CancellationToken);

        outcome.ShouldBe(RegistrationBundleOutcome.Stored);
        var stored = await LoadAsync(second.SubmissionId);
        stored.Status.ShouldBe(Statuses.Error);
        stored.Animals.ShouldHaveSingleItem().Errors.ShouldHaveSingleItem().ErrorCode.ShouldBe("CTWS192");
    }

    [Fact]
    public async Task HandleAsync_DefaultsTheSubmitterAndDropsEmptyOptionalEarTags()
    {
        var message = Message();
        message.Bundle.SubmittedBy = string.Empty;
        message.Bundle.Animals[0].Dam.SurrogateDamEarTag = string.Empty;
        message.Bundle.Animals[0].Sire = null;

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        var stored = await LoadAsync(message.SubmissionId);
        stored.SubmittedBy.ShouldBe(RegistrationBundleMapper.DefaultSubmittedBy);
        var animal = stored.Animals.ShouldHaveSingleItem();
        animal.DamSurrogateEarTag.ShouldBeNull();
        animal.SireEarTag.ShouldBeNull();
    }

    [Fact]
    public async Task HandleAsync_CreatesAPendingAnimalRecordForEachAnimalLinkedToItsSubmission()
    {
        var message = Message(animals: 2);

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        var stored = await LoadAsync(message.SubmissionId);
        var records = await context.Set<Animal>().Include(a => a.Relationships).ToListAsync(TestContext.Current.CancellationToken);
        records.Count.ShouldBe(2);
        foreach (var submissionAnimal in stored.Animals)
        {
            var record = records.Where(r => r.SubmissionAnimalId == submissionAnimal.Id).ShouldHaveSingleItem();
            record.StatusId.ShouldBe(AnimalStatus.NewId);
            record.SubmissionId.ShouldBe(stored.Id);
            record.EarTag.ShouldBe(CtsFormat.EarTag(submissionAnimal.EarTag));
            record.DateBirth.ShouldBe(submissionAnimal.DateBirth);
            record.SexId.ShouldBe(Sex.FemaleId);
            record.BreedId.ShouldBe(1);
            (record.GeneticDam?.RelatedEarTag).ShouldBe(CtsFormat.EarTag(submissionAnimal.DamGeneticEarTag));
            (record.SurrogateDam?.RelatedEarTag).ShouldBe(CtsFormat.EarTag(submissionAnimal.DamSurrogateEarTag));
            (record.Sire?.RelatedEarTag).ShouldBe(CtsFormat.EarTag(submissionAnimal.SireEarTag));
            (record.Sire?.RelatedName).ShouldBe("Example sire");
            foreach (var r in record.Relationships)
            {
                r.IsLinked.ShouldBeFalse();
            } // no parent is registered

            record.CtsStatus.ShouldBe(CtsStatuses.Pending);
            record.Errors.ShouldBeEmpty();
        }

        stored.Animals.ShouldAllBe(a => a.Status == Statuses.Submitted);
    }

    [Fact]
    public async Task HandleAsync_WhenABreedCodeNamesNoBreed_RecordsTheAnimalWithNoBreedAndAnErrorKeepingTheCode()
    {
        var message = Message(animals: 2);
        message.Bundle.Animals[1].Breed = "ZZZ";

        var outcome = await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        outcome.ShouldBe(RegistrationBundleOutcome.Stored);
        context.ChangeTracker.Clear();
        var records = await context.Set<Animal>().Include(a => a.Errors).ToListAsync(TestContext.Current.CancellationToken);
        records.Count.ShouldBe(2);

        var known = records.Where(r => r.EarTag == CtsFormat.EarTag(message.Bundle.Animals[0].EarTag)).ShouldHaveSingleItem();
        known.BreedId.ShouldBe(1);
        known.Errors.ShouldBeEmpty();

        var unknown = records.Where(r => r.EarTag == CtsFormat.EarTag(message.Bundle.Animals[1].EarTag)).ShouldHaveSingleItem();
        unknown.BreedId.ShouldBeNull();
        unknown.SexId.ShouldBe(Sex.FemaleId);
        var error = unknown.Errors.ShouldHaveSingleItem();
        (error.ErrorCode, error.InvalidValue, error.Source).ShouldBe((ValidationRuleCodes.Ctws014, "ZZZ", ErrorSources.Api));
    }

    [Fact]
    public async Task HandleAsync_PutsEachNewAnimalOnItsBirthHoldingWithAConfirmedBirthJourney()
    {
        var message = Message(animals: 2);

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        context.ChangeTracker.Clear();
        var records = await context.Set<Animal>().Include(a => a.Relationships).ToListAsync(TestContext.Current.CancellationToken);
        var births = await context.Set<Movement>().ToListAsync(TestContext.Current.CancellationToken);
        births.Count.ShouldBe(2);
        foreach (var record in records)
        {
            record.CurrentCph.ShouldBe("10/081/1234");
            record.CurrentCphSince.ShouldBe(record.DateBirth);

            var birth = births.Where(m => m.AnimalId == record.Id).ShouldHaveSingleItem();
            birth.Reason.ShouldBe(MovementReasons.Birth);
            birth.OffCph.ShouldBeNull();
            birth.OffStatus.ShouldBeNull();
            birth.OnCph.ShouldBe("10/081/1234");
            birth.OnDate.ShouldBe(record.DateBirth);
            birth.OnStatus.ShouldBe(MovementSideStatuses.Confirmed);
            birth.OnConfirmedBy.ShouldBe("test user");
            birth.OnConfirmedAt.ShouldBe(clock.GetUtcNow());
            birth.OnSubmissionId.ShouldBe(await SubmissionIdAsync(message.SubmissionId));
            birth.OnCtsStatus.ShouldBeNull();
        }
    }

    [Fact]
    public async Task HandleAsync_RecordsTheBirthHoldingOfEachNewAnimal()
    {
        var message = Message(animals: 2);

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        context.ChangeTracker.Clear();
        var records = await context.Set<Animal>().Include(a => a.Relationships).ToListAsync(TestContext.Current.CancellationToken);
        records.ShouldAllBe(r => r.BirthCph == "10/081/1234");
    }

    [Fact]
    public async Task HandleAsync_WhenAnAnimalIsRegisteredAfterItDied_RecordsItDeadWithADeathJourneyAndADeadEarTag()
    {
        var message = Message(animals: 2);
        var dead = message.Bundle.Animals[0];
        dead.Death = new DeathRequest { Cph = "20/123/4567", DateOfDeath = new DateOnly(2026, 2, 5), Reason = "stillborn" };
        var tags = message.Bundle.Animals.Select(a => EarTag.Normalise(a.EarTag)).ToList();
        await SeedEarTagsAsync([.. tags.Select(t => new EarTag(t, "10/081/1234"))]);

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        context.ChangeTracker.Clear();
        var records = await context.Set<Animal>().Include(a => a.Relationships).ToListAsync(TestContext.Current.CancellationToken);
        var movements = await context.Set<Movement>().ToListAsync(TestContext.Current.CancellationToken);

        var deadRecord = records.Where(r => r.IsDead).ShouldHaveSingleItem();
        deadRecord.IsDead.ShouldBeTrue();
        deadRecord.BirthCph.ShouldBe("10/081/1234");
        deadRecord.CurrentCph.ShouldBeNull();
        deadRecord.DeathCph.ShouldBe("20/123/4567");
        deadRecord.DateOfDeath.ShouldBe(new DateOnly(2026, 2, 5));
        deadRecord.DeathReason.ShouldBe("stillborn");

        movements.Where(m => m.AnimalId == deadRecord.Id && m.Reason == MovementReasons.Birth).ShouldHaveSingleItem();
        var death = movements.Where(m => m.AnimalId == deadRecord.Id && m.Reason == MovementReasons.Death).ShouldHaveSingleItem();
        death.OffCph.ShouldBe("10/081/1234");
        death.OffDate.ShouldBe(new DateOnly(2026, 2, 5));
        death.OffStatus.ShouldBe(MovementSideStatuses.Confirmed);
        death.OffSubmissionId.ShouldBe(await SubmissionIdAsync(message.SubmissionId));

        var live = records.Where(r => !r.IsDead).ShouldHaveSingleItem();
        live.CurrentCph.ShouldBe("10/081/1234");
        movements.ShouldNotContain(m => m.AnimalId == live.Id && m.Reason == MovementReasons.Death);

        (await LoadEarTagAsync(tags[0])).Status.ShouldBe(EarTagStatus.Dead);
        (await LoadEarTagAsync(tags[1])).Status.ShouldBe(EarTagStatus.Used);
    }

    [Fact]
    public async Task HandleAsync_GivesARejectedEarTagNoBirthJourney()
    {
        var message = Message(animals: 2);
        message.Bundle.Animals[1].EarTag = message.Bundle.Animals[0].EarTag;

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        (await context.Set<Movement>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_WhenAnEarTagIsAlreadyAllocated_CreatesNoRecordForItAndRejectsItWithCtws192()
    {
        var first = Message(animals: 1);
        await CreateHandler().HandleAsync(first, TestContext.Current.CancellationToken);

        // The second bundle reuses the first animal's tag, written differently, alongside a new animal.
        var second = Message(animals: 2);
        second.Bundle.Animals[0].EarTag = first.Bundle.Animals[0].EarTag.Replace(" ", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        await CreateHandler().HandleAsync(second, TestContext.Current.CancellationToken);

        var stored = await LoadAsync(second.SubmissionId);
        var reused = stored.Animals.Single(a => a.EarTag == second.Bundle.Animals[0].EarTag);
        var fresh = stored.Animals.Single(a => a.EarTag == second.Bundle.Animals[1].EarTag);
        reused.Status.ShouldBe(Statuses.Error);
        var error = reused.Errors.ShouldHaveSingleItem();
        error.ErrorCode.ShouldBe("CTWS192");
        error.ErrorText.ShouldBe("Ear Tag has already been used");
        fresh.Status.ShouldBe(Statuses.Submitted);

        var records = await context.Set<Animal>().Include(a => a.Relationships).ToListAsync(TestContext.Current.CancellationToken);
        records.Count.ShouldBe(2);
        var firstId = await SubmissionIdAsync(first.SubmissionId);
        records.Where(r => r.EarTag == CtsFormat.EarTag(first.Bundle.Animals[0].EarTag) && r.SubmissionId == firstId).ShouldHaveSingleItem();
        records.Where(r => r.SubmissionAnimalId == fresh.Id).ShouldHaveSingleItem();
        stored.Status.ShouldBe(Statuses.Submitted);
    }

    [Fact]
    public async Task HandleAsync_WhenAnEarTagIsRepeatedInTheBundle_CreatesOneRecordAndRejectsTheRepeatWithCtws204()
    {
        var message = Message(animals: 2);
        message.Bundle.Animals[1].EarTag = message.Bundle.Animals[0].EarTag;

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        var stored = await LoadAsync(message.SubmissionId);
        var record = await context.Set<Animal>().SingleAsync(TestContext.Current.CancellationToken);
        var created = stored.Animals.Where(a => a.Id == record.SubmissionAnimalId).ShouldHaveSingleItem();
        created.Status.ShouldBe(Statuses.Submitted);
        var repeat = stored.Animals.Where(a => a.Id != record.SubmissionAnimalId).ShouldHaveSingleItem();
        repeat.Status.ShouldBe(Statuses.Error);
        repeat.Errors.ShouldHaveSingleItem().ErrorCode.ShouldBe("CTWS204");
    }

    [Fact]
    public async Task HandleAsync_WhenTheMessageIsRedelivered_DoesNotCreateTheAnimalRecordsAgain()
    {
        var message = Message(animals: 2);
        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        (await context.Set<Animal>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(2);
        foreach (var a in (await LoadAsync(message.SubmissionId)).Animals)
        {
            a.Errors.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task HandleAsync_WhenTheSaveFails_StoresNeitherTheBundleNorItsAnimalRecords()
    {
        var message = Message();
        var failing = new TestDbContext(
            new DbContextOptionsBuilder<TestDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
            failSaves: true);
        var handler = new RegistrationBundleHandler(failing, clock, NullLogger<RegistrationBundleHandler>.Instance);

        await Should.ThrowAsync<DbUpdateException>(() => handler.HandleAsync(message, TestContext.Current.CancellationToken));

        failing.ChangeTracker.Clear();
        (await failing.Set<Submission>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(0);
        (await failing.Set<Animal>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsync_MarksTheNewEarTagOfEachAnimalAsUsedByTheSubmitter()
    {
        var message = Message(animals: 2);
        var tags = message.Bundle.Animals.Select(a => EarTag.Normalise(a.EarTag)).ToList();
        const string unrelated = "UK999999999999";
        await SeedEarTagsAsync([.. tags.Append(unrelated).Select(t => new EarTag(t, "10/081/1234"))]);

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        foreach (var tag in tags)
        {
            var stored = await LoadEarTagAsync(tag);
            stored.Status.ShouldBe(EarTagStatus.Used);
            stored.StatusChangedBy.ShouldBe("test user");
        }

        (await LoadEarTagAsync(unrelated)).Status.ShouldBe(EarTagStatus.New);
    }

    [Fact]
    public async Task HandleAsync_MarksAnOlderFormatEarTagAsUsed_AlthoughTheAnimalRecordKeepsItsSpaces()
    {
        var message = Message();
        message.Bundle.Animals[0].EarTag = "UK A1213 00003";
        await SeedEarTagsAsync(new EarTag("UKA121300003", "10/081/1234"));

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        (await LoadEarTagAsync("UKA121300003")).Status.ShouldBe(EarTagStatus.Used);
        (await context.Set<Animal>().SingleAsync(TestContext.Current.CancellationToken)).EarTag.ShouldBe("UK A1213 00003");
    }

    [Theory]
    [InlineData(EarTagStatus.Cancelled)]
    [InlineData(EarTagStatus.Used)]
    [InlineData(EarTagStatus.Dead)]
    public async Task HandleAsync_WhenTheEarTagIsNotNew_LeavesItUnchangedAndStillStoresTheBundle(EarTagStatus status)
    {
        var message = Message();
        var tag = EarTag.Normalise(message.Bundle.Animals[0].EarTag);
        await SeedEarTagsAsync(new EarTag(tag, "10/081/1234", status));

        var outcome = await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        outcome.ShouldBe(RegistrationBundleOutcome.Stored);
        var stored = await LoadEarTagAsync(tag);
        stored.Status.ShouldBe(status);
        stored.StatusChangedBy.ShouldBeNull();
        (await context.Set<Animal>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_WhenTheEarTagIsNotInTheEarTagTable_StillStoresTheBundleAndAddsNoEarTag()
    {
        var outcome = await CreateHandler().HandleAsync(Message(), TestContext.Current.CancellationToken);

        outcome.ShouldBe(RegistrationBundleOutcome.Stored);
        (await context.Set<EarTag>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(0);
        (await context.Set<Animal>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
    }

    /// <summary>
    /// A bundle message. Each call uses a new herd number in its ear tags, because an ear tag identifies one animal
    /// across every bundle stored in the same database.
    /// </summary>
    /// <param name="animals">The number of animals in the bundle.</param>
    /// <returns>The message.</returns>
    internal static RegistrationBundleMessage Message(int animals = 1) => Message(animals, Random.Shared.Next(100000, 1000000));

    internal static RegistrationBundleMessage Message(int animals, int herd) => new()
    {
        SubmissionId = Guid.NewGuid(),
        CorrelationId = "corr-925",
        AcceptedAt = DateTimeOffset.UtcNow,
        Bundle = new RegistrationBundleRequest
        {
            ClientReference = "REG-925",
            Holding = new HoldingRequest { Cph = "10/081/1234" },
            SubmittedBy = "test user",
            Animals = Enumerable.Range(1, animals).Select(i => new AnimalRegistrationRequest
            {
                EarTag = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"UK {herd / 10000:D2} {herd % 10000:D4} 10000{i}"),
                DateOfBirth = new DateOnly(2026, 2, i),
                Sex = "female",
                Breed = "AA",
                Dam = new DamRegistrationRequest
                {
                    Type = "surrogate",
                    GeneticDamEarTag = "UK 12 3456 000002",
                    SurrogateDamEarTag = "UK 12 3456 000003",
                },
                Sire = new SireRegistrationRequest { EarTag = "UK 12 3456 000010", Name = "Example sire" },
            }).ToList(),
        },
    };

    private RegistrationBundleHandler CreateHandler() =>
        new(context, clock, NullLogger<RegistrationBundleHandler>.Instance);

    private async Task SeedEarTagsAsync(params EarTag[] earTags)
    {
        context.Set<EarTag>().AddRange(earTags);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        context.ChangeTracker.Clear();
    }

    private async Task<EarTag> LoadEarTagAsync(string tag)
    {
        context.ChangeTracker.Clear();
        return await context.Set<EarTag>().SingleAsync(t => t.Tag == tag, TestContext.Current.CancellationToken);
    }

    private async Task<Submission> LoadAsync(Guid id)
    {
        context.ChangeTracker.Clear();
        return await context.Set<Submission>()
            .Include(s => s.Animals).ThenInclude(a => a.Errors)
            .SingleAsync(s => s.Reference == id, TestContext.Current.CancellationToken);
    }

    private Task<long> SubmissionIdAsync(Guid reference) =>
        context.Set<Submission>()
            .Where(s => s.Reference == reference)
            .Select(s => s.Id)
            .SingleAsync(TestContext.Current.CancellationToken);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TestDbContext(DbContextOptions<TestDbContext> options, bool failSaves = false) : DbContext(options)
    {
        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
            failSaves ? throw new DbUpdateException("The save failed.") : base.SaveChangesAsync(cancellationToken);

        // The real mappings, on the in-memory provider, which assigns the IDs a Postgres identity column would.
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyCattleMappings();
    }
}
