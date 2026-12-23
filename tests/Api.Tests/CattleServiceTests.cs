// <copyright file="CattleServiceTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Data.Mappings;
using Defra.Livestock.Api.Models;
using Defra.Livestock.Api.Services;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.EntityFrameworkCore;

public class CattleServiceTests
{
    private readonly CattleService service;
    private readonly TestDbContext context;

    public CattleServiceTests()
    {
        var dbName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        context = new TestDbContext(options);
        service = new CattleService(context);

        // The breeds the tests use (cattle.breed is loaded by the changelog in a real database).
        context.AddRange(new Breed(1, "AA", "Aberdeen Angus"), new Breed(132, "HF", "Holstein Friesian"));
        context.SaveChanges();
    }

    [Fact]
    public async Task GetCattleDetailsAsync_ReturnsWhatTheDatabaseHoldsAboutTheAnimal()
    {
        var cph = "12/345/6789";
        var born = new DateOnly(2026, 3, 1);
        var submission = new Submission("ref1", cph, "user1");
        var submissionAnimal = submission.AddAnimal(
            "UK123456700001",
            dateBirth: born,
            sex: "Female",
            breed: "AA",
            damType: "Surrogate",
            damGeneticEarTag: "UK123456700010",
            damSurrogateEarTag: "UK123456700020",
            sireEarTag: "UK123456700030",
            sireName: "Big Ben");
        var animal = new Animal(submissionAnimal, "UK123456700001", context.Set<Breed>().Local.Single(b => b.Id == 1), Sex.FemaleId);
        animal.PlaceOnHolding(cph, born, DateTimeOffset.UtcNow);
        context.Add(submission);
        context.Add(animal);
        context.Add(Movement.Birth(animal, cph, born, submission, "user1", DateTimeOffset.UtcNow));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var details = await service.GetCattleDetailsAsync("uk1234567 00001", TestContext.Current.CancellationToken);

        Assert.Equal("UK123456700001", details.EarTag);
        Assert.Equal("Cattle", details.Species);
        Assert.Equal("Female", details.Sex);
        Assert.Equal(born, details.DateBirth);
        Assert.Equal(DateOnly.FromDateTime(animal.CreatedAt.UtcDateTime), details.DateRegistered);
        Assert.Equal(born, details.DateOnCph);
        Assert.Equal(cph, details.CurrentLocation?.Identifier);
        Assert.Equal(cph, details.RegisteredLocation?.Identifier);
        Assert.Null(details.DeathLocation);
        Assert.Equal("AA", details.BreedCode);
        Assert.Equal("Alive", details.State);
        Assert.Null(details.RestrictionStatus);
        Assert.Equal("surrogate", details.DamType);
        Assert.Equal("UK123456700010", details.GeneticDamEarTag);
        Assert.Equal("UK123456700020", details.SurrogateDamEarTag);
        Assert.Equal("UK123456700030", details.SireEarTag);
        Assert.Equal("Big Ben", details.SireName);
    }

    [Fact]
    public async Task GetCattleDetailsAsync_ReportsADeadAnimalWithItsDeathLocationAndNoCurrentHolding()
    {
        var cph = "12/345/6789";
        var abattoir = "55/555/5555";
        var born = new DateOnly(2026, 3, 1);
        var died = new DateOnly(2026, 9, 1);
        var submission = new Submission("ref1", cph, "user1");
        var animal = new Animal(submission.AddAnimal("UK123456700001", dateBirth: born), "UK123456700001");
        animal.PlaceOnHolding(cph, born, DateTimeOffset.UtcNow);
        animal.RecordDeath(died, DateTimeOffset.UtcNow);
        var death = Movement.ReportedOff(animal, MovementReasons.Death, cph, died, submission, "user1", DateTimeOffset.UtcNow);
        death.ConfirmOn(abattoir, died, submission, "abattoir1", DateTimeOffset.UtcNow);
        context.Add(submission);
        context.Add(animal);
        context.Add(Movement.Birth(animal, cph, born, submission, "user1", DateTimeOffset.UtcNow));
        context.Add(death);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var details = await service.GetCattleDetailsAsync("UK123456700001", TestContext.Current.CancellationToken);

        Assert.Equal("Dead", details.State);
        Assert.Null(details.CurrentLocation);
        Assert.Null(details.DateOnCph);
        Assert.Equal(cph, details.RegisteredLocation?.Identifier);
        Assert.Equal(abattoir, details.DeathLocation?.Identifier);
    }

    [Fact]
    public async Task GetCattleDetailsAsync_WorksOutTheDamTypeFromTheDams_WhenNoneWasGiven()
    {
        var submission = new Submission("ref1", "12/345/6789", "user1");
        await StoreAnimalAsync(submission, "UK123456700001", "12/345/6789", new DateOnly(2026, 3, 1));
        var genetic = submission.AddAnimal("UK123456700002", damGeneticEarTag: "UK123456700010");
        context.Add(genetic);
        context.Add(new Animal(genetic, "UK123456700002"));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var noDams = await service.GetCattleDetailsAsync("UK123456700001", TestContext.Current.CancellationToken);
        var geneticOnly = await service.GetCattleDetailsAsync("UK123456700002", TestContext.Current.CancellationToken);

        Assert.Null(noDams.DamType);
        Assert.Equal("genetic", geneticOnly.DamType);
    }

    [Fact]
    public async Task GetCattleDetailsAsync_ListsTheCowsCalves_OldestFirst_WithTheirAgeSexAndStatus()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
        var cows = new CattleService(context, clock);
        var submission = new Submission("ref1", "12/345/6789", "user1");
        await StoreAnimalAsync(submission, "UK123456700001", "12/345/6789", new DateOnly(2020, 4, 1), sex: "Female");
        await StoreCalfAsync(submission, "UK123456700003", new DateOnly(2026, 3, 20), "Female", surrogateTag: "UK123456700001", geneticTag: "UK123456700099");
        await StoreCalfAsync(submission, "UK123456700002", new DateOnly(2025, 1, 15), "Male", geneticTag: "UK123456700001", then: calf =>
        {
            calf.StartProcessing("lis", DateTimeOffset.UtcNow);
            calf.Activate("lis", DateTimeOffset.UtcNow);
            calf.RecordDeath(new DateOnly(2025, 6, 14), DateTimeOffset.UtcNow);
        });
        await StoreCalfAsync(submission, "UK123456700004", null, null, geneticTag: "UK123456700001");
        await StoreCalfAsync(submission, "UK123456700005", new DateOnly(2026, 5, 1), "Female", geneticTag: "UK123456700098");

        var details = await cows.GetCattleDetailsAsync("UK123456700001", ct);

        Assert.Equal(
            [
                ("UK123456700004", (DateOnly?)null, (int?)null, "Alive", (DateOnly?)null, "Unknown", "New", "genetic"),
                ("UK123456700002", new DateOnly(2025, 1, 15), 4, "Dead", new DateOnly(2025, 6, 14), "Male", "Active", "genetic"), // died at 4 months
                ("UK123456700003", new DateOnly(2026, 3, 20), 8, "Alive", null, "Female", "New", "surrogate"),
            ],
            details.Calves.Select(c => (c.EarTag, c.DateBirth, c.AgeInMonths, c.State, c.DateDeath, c.Sex, c.Status, c.DamType)));
    }

    [Fact]
    public async Task GetCattleDetailsAsync_ListsNoCalves_WhenTheAnimalHasNone()
    {
        var submission = new Submission("ref1", "12/345/6789", "user1");
        await StoreAnimalAsync(submission, "UK123456700001", "12/345/6789", new DateOnly(2026, 3, 1));

        var details = await service.GetCattleDetailsAsync("UK123456700001", TestContext.Current.CancellationToken);

        Assert.Empty(details.Calves);
    }

    [Theory]
    [InlineData("UK999999900001")]
    [InlineData(" ")]
    public async Task GetCattleDetailsAsync_ThrowsNotFound_WhenTheDatabaseHasNoRecordOfTheAnimal(string earTag)
    {
        // An animal named only in a submission that was rejected before an animal record was made is not found.
        var submission = new Submission("ref1", "12/345/6789", "user1");
        submission.AddAnimal("UK999999900001");
        context.Add(submission);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.GetCattleDetailsAsync(earTag, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetCattleForHoldingAsync_ListsTheAnimalsCurrentlyOnTheHoldingFromTheDatabase()
    {
        var cph = "12/345/6789";
        var submission = new Submission("ref1", cph, "user1");
        var here = await StoreAnimalAsync(submission, "UK123456700001", cph, new DateOnly(2026, 3, 1), sex: "Female", breed: "AA");
        await StoreAnimalAsync(submission, "UK123456700002", "98/765/4321", new DateOnly(2026, 3, 1));

        var result = (await service.GetCattleForHoldingAsync(cph, null, TestContext.Current.CancellationToken)).ToList();

        var animal = Assert.Single(result);
        Assert.Equal(here.EarTag, animal.EarTag);
        Assert.Equal(new DateOnly(2026, 3, 1), animal.DateOnCph);
        Assert.Equal("Female", animal.Sex);
        Assert.Equal("AA", animal.Breed);
        Assert.Equal("AA", animal.BreedCode);
        Assert.Equal("New", animal.Status);
    }

    [Fact]
    public async Task GetCattleForHoldingAsync_ReturnsTheCtsErrorsRecordedAgainstTheAnimal()
    {
        var cph = "12/345/6789";
        var submission = new Submission("ref1", cph, "user1");
        await StoreAnimalAsync(
            submission,
            "UK123456700001",
            cph,
            new DateOnly(2026, 3, 1),
            animal => animal.RecordCtsOutcome(CtsStatuses.Rejected, [("CTWS192", "Ear tag already allocated")], DateTimeOffset.UtcNow));

        var animal = Assert.Single(await service.GetCattleForHoldingAsync(cph, null, TestContext.Current.CancellationToken));

        // CTS only adds to LIS's record: the animal stays pending until its passport is issued.
        Assert.Equal("New", animal.Status);
        var error = Assert.Single(animal.Errors);
        Assert.Equal("CTWS192", error.ErrorCode);
        Assert.Equal("Ear tag already allocated", error.ErrorText);
    }

    [Fact]
    public async Task GetCattleForHoldingAsync_LeavesOutAnimalsThatMovedOffOrDied()
    {
        var cph = "12/345/6789";
        var submission = new Submission("ref1", cph, "user1");
        var born = new DateOnly(2026, 3, 1);
        await StoreAnimalAsync(submission, "UK123456700001", cph, born);
        await StoreAnimalAsync(submission, "UK123456700002", cph, born, a => a.TakeOffHolding(born.AddDays(10), DateTimeOffset.UtcNow));
        await StoreAnimalAsync(submission, "UK123456700003", cph, born, a => a.RecordDeath(born.AddDays(20), DateTimeOffset.UtcNow));

        var result = await service.GetCattleForHoldingAsync(cph, null, TestContext.Current.CancellationToken);

        Assert.Equal(["UK123456700001"], result.Select(c => c.EarTag));
    }

    [Theory]
    [InlineData("12-345-6789")]
    [InlineData("123456789")]
    [InlineData(" 12/345/6789 ")]
    public async Task GetCattleForHoldingAsync_MatchesTheStoredHoldingWhateverTheSeparators(string requested)
    {
        var submission = new Submission("ref1", "12/345/6789", "user1");
        await StoreAnimalAsync(submission, "UK123456700001", "12/345/6789", new DateOnly(2026, 3, 1));

        var result = await service.GetCattleForHoldingAsync(requested, null, TestContext.Current.CancellationToken);

        Assert.Single(result);
    }

    [Fact]
    public async Task GetCattleForHoldingAsync_AppliesTheSearchFilters()
    {
        var cph = "12/345/6789";
        var submission = new Submission("ref1", cph, "user1");
        var born = new DateOnly(2026, 3, 1);
        await StoreAnimalAsync(submission, "UK123456700001", cph, born, sex: "Female", breed: "AA");
        await StoreAnimalAsync(submission, "UK123456700002", cph, born, sex: "Male", breed: "AA");
        await StoreAnimalAsync(submission, "UK123456700003", cph, born, sex: "Female", breed: "HF");

        var females = (await service.GetCattleForHoldingAsync(cph, new CattleFilter(Sex: "female"), TestContext.Current.CancellationToken))
            .Select(c => c.EarTag);
        var byTag = (await service.GetCattleForHoldingAsync(cph, new CattleFilter(EarTag: "700 002"), TestContext.Current.CancellationToken))
            .Select(c => c.EarTag);
        var byBreed = (await service.GetCattleForHoldingAsync(cph, new CattleFilter(Breed: "aa"), TestContext.Current.CancellationToken))
            .Select(c => c.EarTag);
        var unfiltered = await service.GetCattleForHoldingAsync(cph, new CattleFilter(), TestContext.Current.CancellationToken);

        Assert.Equal(["UK123456700001", "UK123456700003"], females);
        Assert.Equal(["UK123456700002"], byTag);
        Assert.Equal(["UK123456700001", "UK123456700002"], byBreed);
        Assert.Equal(3, unfiltered.Count());
    }

    [Fact]
    public async Task GetBundlesForHoldingAsync_ReturnsBundlesWithAnimalsAndErrors()
    {
        // Arrange
        var cph = "12/345/6789";
        var otherCph = "99/888/7777";

        var submission1 = new Submission("ref1", cph, "user1");
        var animal1 = submission1.AddAnimal("UK123456700001", Statuses.Pending);
        animal1.AddError("ERR01", "Test Error 1");
        animal1.AddError("ERR02", "Test Error 2");
        submission1.AddAnimal("UK123456700002", "valid");

        var submission2 = new Submission("ref2", cph, "user2");
        var animal3 = submission2.AddAnimal("UK123456700003", "rejected");
        animal3.AddError("ERR03", "Test Error 3");

        var otherSubmission = new Submission("ref3", otherCph, "user3");
        otherSubmission.AddAnimal("UK999999900001", Statuses.Pending);

        context.Set<Submission>().AddRange(submission1, submission2, otherSubmission);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        var result = (await service.GetBundlesForHoldingAsync(cph)).ToList();

        // Assert
        Assert.Equal(2, result.Count);
        Assert.All(result, b => Assert.Equal(cph, b.CountyParishHolding));

        var bundle1 = result.First(b => b.ClientReference == "ref1");
        Assert.Equal("user1", bundle1.SubmittedBy);
        Assert.Equal(2, bundle1.Animals.Count);

        var a1 = bundle1.Animals.First(a => a.EarTag == "UK123456700001");
        Assert.Equal(2, a1.Errors.Count);
        Assert.Contains(a1.Errors, e => e.ErrorCode == "ERR01" && e.ErrorText == "Test Error 1");
        Assert.Contains(a1.Errors, e => e.ErrorCode == "ERR02" && e.ErrorText == "Test Error 2");

        var a2 = bundle1.Animals.First(a => a.EarTag == "UK123456700002");
        Assert.Empty(a2.Errors);

        var bundle2 = result.First(b => b.ClientReference == "ref2");
        Assert.Equal("user2", bundle2.SubmittedBy);
        Assert.Single(bundle2.Animals);
        Assert.Single(bundle2.Animals[0].Errors);
        Assert.Equal("ERR03", bundle2.Animals[0].Errors[0].ErrorCode);
    }

    [Fact]
    public async Task GetBundlesForHoldingAsync_WhenNoBundles_ReturnsEmptyList()
    {
        // Act
        var result = await service.GetBundlesForHoldingAsync("00/000/0000");

        // Assert
        Assert.Empty(result);
    }

    private async Task<Animal> StoreAnimalAsync(
        Submission submission,
        string earTag,
        string cph,
        DateOnly since,
        Action<Animal>? then = null,
        string? sex = null,
        string? breed = null)
    {
        var submissionAnimal = submission.AddAnimal(earTag, dateBirth: since, sex: sex, breed: breed);
        var animal = new Animal(
            submissionAnimal,
            earTag,
            breed is null ? null : context.Set<Breed>().Local.SingleOrDefault(b => b.Code == breed),
            Sex.IdFor(sex) ?? Sex.UnknownId);
        animal.PlaceOnHolding(cph, since, DateTimeOffset.UtcNow);
        then?.Invoke(animal);

        if (context.Entry(submission).State == EntityState.Detached)
        {
            context.Set<Submission>().Add(submission);
        }
        else
        {
            // The submission is already stored; its new animal has its key set, so it must be added explicitly.
            context.Set<SubmissionAnimal>().Add(submissionAnimal);
        }

        context.Set<Animal>().Add(animal);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return animal;
    }

    // A calf declaring its dams by tag, as registered; not linked to their records (the in-memory provider has no
    // registration flow), so it is found by the dam's tag.
    private async Task StoreCalfAsync(
        Submission submission,
        string earTag,
        DateOnly? born,
        string? sex,
        string? geneticTag = null,
        string? surrogateTag = null,
        Action<Animal>? then = null)
    {
        var submissionAnimal = submission.AddAnimal(
            earTag,
            dateBirth: born,
            sex: sex,
            damType: surrogateTag is null ? "Natural" : "Surrogate",
            damGeneticEarTag: geneticTag,
            damSurrogateEarTag: surrogateTag);
        var calf = new Animal(submissionAnimal, earTag, sexId: Sex.IdFor(sex) ?? Sex.UnknownId);
        then?.Invoke(calf);
        context.Set<SubmissionAnimal>().Add(submissionAnimal);
        context.Set<Animal>().Add(calf);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private class TestDbContext(DbContextOptions<TestDbContext> options)
        : DbContext(options)
    {
        // The real mappings, on the in-memory provider, which assigns the IDs a Postgres identity column would.
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyCattleMappings();
    }
}
