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

        Assert.Equal(RegistrationBundleOutcome.Stored, outcome);
        var stored = await LoadAsync(message.SubmissionId);
        Assert.Equal(Statuses.Submitted, stored.Status);
        Assert.Equal("corr-925", stored.CorrelationId);
        Assert.Equal("REG-925", stored.ClientReference);
        Assert.Equal("10/081/1234", stored.CountyParishHolding);
        Assert.Equal(2, stored.Animals.Count);
        Assert.All(stored.Animals, a => Assert.Equal(Statuses.Submitted, a.Status));
        Assert.Null(stored.ErrorCode);
    }

    [Fact]
    public async Task HandleAsync_WhenTheMessageIsRedelivered_DoesNotStoreASecondTime()
    {
        var message = Message();
        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        var outcome = await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        Assert.Equal(RegistrationBundleOutcome.AlreadyStored, outcome);
        Assert.Equal(1, await context.Set<Submission>().CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HandleAsync_WhenLisTurnsDownEveryAnimal_MarksTheBundleAsErrored()
    {
        var first = Message(animals: 1);
        await CreateHandler().HandleAsync(first, TestContext.Current.CancellationToken);
        var second = Message(animals: 1);
        second.Bundle.Animals[0].EarTag = first.Bundle.Animals[0].EarTag;

        var outcome = await CreateHandler().HandleAsync(second, TestContext.Current.CancellationToken);

        Assert.Equal(RegistrationBundleOutcome.Stored, outcome);
        var stored = await LoadAsync(second.SubmissionId);
        Assert.Equal(Statuses.Error, stored.Status);
        Assert.Equal("CTWS192", Assert.Single(Assert.Single(stored.Animals).Errors).ErrorCode);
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
        Assert.Equal(RegistrationBundleMapper.DefaultSubmittedBy, stored.SubmittedBy);
        var animal = Assert.Single(stored.Animals);
        Assert.Null(animal.DamSurrogateEarTag);
        Assert.Null(animal.SireEarTag);
    }

    [Fact]
    public async Task HandleAsync_CreatesAPendingAnimalRecordForEachAnimalLinkedToItsSubmission()
    {
        var message = Message(animals: 2);

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        var stored = await LoadAsync(message.SubmissionId);
        var records = await context.Set<Animal>().Include(a => a.Relationships).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, records.Count);
        foreach (var submissionAnimal in stored.Animals)
        {
            var record = Assert.Single(records, r => r.SubmissionAnimalId == submissionAnimal.Id);
            Assert.Equal(AnimalStatuses.Pending, record.Status);
            Assert.Equal(stored.Id, record.SubmissionId);
            Assert.Equal(CtsFormat.EarTag(submissionAnimal.EarTag), record.EarTag);
            Assert.Equal(submissionAnimal.DateBirth, record.DateBirth);
            Assert.Equal(Sex.FemaleId, record.SexId);
            Assert.Equal(1, record.BreedId);
            Assert.Equal(CtsFormat.EarTag(submissionAnimal.DamGeneticEarTag), record.GeneticDam?.RelatedEarTag);
            Assert.Equal(CtsFormat.EarTag(submissionAnimal.DamSurrogateEarTag), record.SurrogateDam?.RelatedEarTag);
            Assert.Equal(CtsFormat.EarTag(submissionAnimal.SireEarTag), record.Sire?.RelatedEarTag);
            Assert.Equal("Example sire", record.Sire?.RelatedName);
            Assert.All(record.Relationships, r => Assert.False(r.IsLinked)); // no parent is registered
            Assert.Equal(CtsStatuses.Pending, record.CtsStatus);
            Assert.Empty(record.Errors);
        }

        Assert.All(stored.Animals, a => Assert.Equal(Statuses.Submitted, a.Status));
    }

    [Fact]
    public async Task HandleAsync_WhenABreedCodeNamesNoBreed_RecordsTheAnimalWithNoBreedAndAnErrorKeepingTheCode()
    {
        var message = Message(animals: 2);
        message.Bundle.Animals[1].Breed = "ZZZ";

        var outcome = await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        Assert.Equal(RegistrationBundleOutcome.Stored, outcome);
        context.ChangeTracker.Clear();
        var records = await context.Set<Animal>().Include(a => a.Errors).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, records.Count);

        var known = Assert.Single(records, r => r.EarTag == CtsFormat.EarTag(message.Bundle.Animals[0].EarTag));
        Assert.Equal(1, known.BreedId);
        Assert.Empty(known.Errors);

        var unknown = Assert.Single(records, r => r.EarTag == CtsFormat.EarTag(message.Bundle.Animals[1].EarTag));
        Assert.Null(unknown.BreedId);
        Assert.Equal(Sex.FemaleId, unknown.SexId);
        var error = Assert.Single(unknown.Errors);
        Assert.Equal((ValidationRuleCodes.Ctws014, "ZZZ", ErrorSources.Api), (error.ErrorCode, error.InvalidValue, error.Source));
    }

    [Fact]
    public async Task HandleAsync_PutsEachNewAnimalOnItsBirthHoldingWithAConfirmedBirthJourney()
    {
        var message = Message(animals: 2);

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        context.ChangeTracker.Clear();
        var records = await context.Set<Animal>().Include(a => a.Relationships).ToListAsync(TestContext.Current.CancellationToken);
        var births = await context.Set<Movement>().ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, births.Count);
        foreach (var record in records)
        {
            Assert.Equal("10/081/1234", record.CurrentCph);
            Assert.Equal(record.DateBirth, record.CurrentCphSince);

            var birth = Assert.Single(births, m => m.AnimalId == record.Id);
            Assert.Equal(MovementReasons.Birth, birth.Reason);
            Assert.Null(birth.OffCph);
            Assert.Null(birth.OffStatus);
            Assert.Equal("10/081/1234", birth.OnCph);
            Assert.Equal(record.DateBirth, birth.OnDate);
            Assert.Equal(MovementSideStatuses.Confirmed, birth.OnStatus);
            Assert.Equal("test user", birth.OnConfirmedBy);
            Assert.Equal(clock.GetUtcNow(), birth.OnConfirmedAt);
            Assert.Equal(await SubmissionIdAsync(message.SubmissionId), birth.OnSubmissionId);
            Assert.Null(birth.OnCtsStatus);
        }
    }

    [Fact]
    public async Task HandleAsync_RecordsTheBirthHoldingOfEachNewAnimal()
    {
        var message = Message(animals: 2);

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        context.ChangeTracker.Clear();
        var records = await context.Set<Animal>().Include(a => a.Relationships).ToListAsync(TestContext.Current.CancellationToken);
        Assert.All(records, r => Assert.Equal("10/081/1234", r.BirthCph));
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

        var deadRecord = Assert.Single(records, r => r.IsDead);
        Assert.Equal(AnimalStatuses.Dead, deadRecord.Status);
        Assert.Equal("10/081/1234", deadRecord.BirthCph);
        Assert.Null(deadRecord.CurrentCph);
        Assert.Equal("20/123/4567", deadRecord.DeathCph);
        Assert.Equal(new DateOnly(2026, 2, 5), deadRecord.DateOfDeath);
        Assert.Equal("stillborn", deadRecord.DeathReason);

        Assert.Single(movements, m => m.AnimalId == deadRecord.Id && m.Reason == MovementReasons.Birth);
        var death = Assert.Single(movements, m => m.AnimalId == deadRecord.Id && m.Reason == MovementReasons.Death);
        Assert.Equal("10/081/1234", death.OffCph);
        Assert.Equal(new DateOnly(2026, 2, 5), death.OffDate);
        Assert.Equal(MovementSideStatuses.Confirmed, death.OffStatus);
        Assert.Equal(await SubmissionIdAsync(message.SubmissionId), death.OffSubmissionId);

        var live = Assert.Single(records, r => !r.IsDead);
        Assert.Equal("10/081/1234", live.CurrentCph);
        Assert.DoesNotContain(movements, m => m.AnimalId == live.Id && m.Reason == MovementReasons.Death);

        Assert.Equal(EarTagStatus.Dead, (await LoadEarTagAsync(tags[0])).Status);
        Assert.Equal(EarTagStatus.Used, (await LoadEarTagAsync(tags[1])).Status);
    }

    [Fact]
    public async Task HandleAsync_GivesARejectedEarTagNoBirthJourney()
    {
        var message = Message(animals: 2);
        message.Bundle.Animals[1].EarTag = message.Bundle.Animals[0].EarTag;

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        Assert.Equal(1, await context.Set<Movement>().CountAsync(TestContext.Current.CancellationToken));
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
        Assert.Equal(Statuses.Error, reused.Status);
        var error = Assert.Single(reused.Errors);
        Assert.Equal("CTWS192", error.ErrorCode);
        Assert.Equal("Ear Tag has already been used", error.ErrorText);
        Assert.Equal(Statuses.Submitted, fresh.Status);

        var records = await context.Set<Animal>().Include(a => a.Relationships).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, records.Count);
        var firstId = await SubmissionIdAsync(first.SubmissionId);
        Assert.Single(records, r => r.EarTag == CtsFormat.EarTag(first.Bundle.Animals[0].EarTag) && r.SubmissionId == firstId);
        Assert.Single(records, r => r.SubmissionAnimalId == fresh.Id);
        Assert.Equal(Statuses.Submitted, stored.Status);
    }

    [Fact]
    public async Task HandleAsync_WhenAnEarTagIsRepeatedInTheBundle_CreatesOneRecordAndRejectsTheRepeatWithCtws204()
    {
        var message = Message(animals: 2);
        message.Bundle.Animals[1].EarTag = message.Bundle.Animals[0].EarTag;

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        var stored = await LoadAsync(message.SubmissionId);
        var record = await context.Set<Animal>().SingleAsync(TestContext.Current.CancellationToken);
        var created = Assert.Single(stored.Animals, a => a.Id == record.SubmissionAnimalId);
        Assert.Equal(Statuses.Submitted, created.Status);
        var repeat = Assert.Single(stored.Animals, a => a.Id != record.SubmissionAnimalId);
        Assert.Equal(Statuses.Error, repeat.Status);
        Assert.Equal("CTWS204", Assert.Single(repeat.Errors).ErrorCode);
    }

    [Fact]
    public async Task HandleAsync_WhenTheMessageIsRedelivered_DoesNotCreateTheAnimalRecordsAgain()
    {
        var message = Message(animals: 2);
        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        Assert.Equal(2, await context.Set<Animal>().CountAsync(TestContext.Current.CancellationToken));
        Assert.All((await LoadAsync(message.SubmissionId)).Animals, a => Assert.Empty(a.Errors));
    }

    [Fact]
    public async Task HandleAsync_WhenTheSaveFails_StoresNeitherTheBundleNorItsAnimalRecords()
    {
        var message = Message();
        var failing = new TestDbContext(
            new DbContextOptionsBuilder<TestDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
            failSaves: true);
        var handler = new RegistrationBundleHandler(failing, clock, NullLogger<RegistrationBundleHandler>.Instance);

        await Assert.ThrowsAsync<DbUpdateException>(() => handler.HandleAsync(message, TestContext.Current.CancellationToken));

        failing.ChangeTracker.Clear();
        Assert.Equal(0, await failing.Set<Submission>().CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, await failing.Set<Animal>().CountAsync(TestContext.Current.CancellationToken));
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
            Assert.Equal(EarTagStatus.Used, stored.Status);
            Assert.Equal("test user", stored.StatusChangedBy);
        }

        Assert.Equal(EarTagStatus.New, (await LoadEarTagAsync(unrelated)).Status);
    }

    [Fact]
    public async Task HandleAsync_MarksAnOlderFormatEarTagAsUsed_AlthoughTheAnimalRecordKeepsItsSpaces()
    {
        var message = Message();
        message.Bundle.Animals[0].EarTag = "UK A1213 00003";
        await SeedEarTagsAsync(new EarTag("UKA121300003", "10/081/1234"));

        await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        Assert.Equal(EarTagStatus.Used, (await LoadEarTagAsync("UKA121300003")).Status);
        Assert.Equal("UK A1213 00003", (await context.Set<Animal>().SingleAsync(TestContext.Current.CancellationToken)).EarTag);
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

        Assert.Equal(RegistrationBundleOutcome.Stored, outcome);
        var stored = await LoadEarTagAsync(tag);
        Assert.Equal(status, stored.Status);
        Assert.Null(stored.StatusChangedBy);
        Assert.Equal(1, await context.Set<Animal>().CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HandleAsync_WhenTheEarTagIsNotInTheEarTagTable_StillStoresTheBundleAndAddsNoEarTag()
    {
        var outcome = await CreateHandler().HandleAsync(Message(), TestContext.Current.CancellationToken);

        Assert.Equal(RegistrationBundleOutcome.Stored, outcome);
        Assert.Equal(0, await context.Set<EarTag>().CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, await context.Set<Animal>().CountAsync(TestContext.Current.CancellationToken));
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
