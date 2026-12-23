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

        details.EarTag.ShouldBe("UK123456700001");
        details.Species.ShouldBe("Cattle");
        details.Sex.ShouldBe("Female");
        details.DateBirth.ShouldBe(born);
        details.DateRegistered.ShouldBe(DateOnly.FromDateTime(animal.CreatedAt.UtcDateTime));
        details.DateOnCph.ShouldBe(born);
        (details.CurrentLocation?.Identifier).ShouldBe(cph);
        (details.RegisteredLocation?.Identifier).ShouldBe(cph);
        details.DeathLocation.ShouldBeNull();
        details.BreedCode.ShouldBe("AA");
        details.State.ShouldBe("Alive");
        details.RestrictionStatus.ShouldBeNull();
        details.DamType.ShouldBe("surrogate");
        details.GeneticDamEarTag.ShouldBe("UK123456700010");
        details.SurrogateDamEarTag.ShouldBe("UK123456700020");
        details.SireEarTag.ShouldBe("UK123456700030");
        details.SireName.ShouldBe("Big Ben");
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

        details.State.ShouldBe("Dead");
        details.CurrentLocation.ShouldBeNull();
        details.DateOnCph.ShouldBeNull();
        (details.RegisteredLocation?.Identifier).ShouldBe(cph);
        (details.DeathLocation?.Identifier).ShouldBe(abattoir);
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

        noDams.DamType.ShouldBeNull();
        geneticOnly.DamType.ShouldBe("genetic");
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

        await Should.ThrowAsync<NotFoundException>(() =>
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

        var animal = result.ShouldHaveSingleItem();
        animal.EarTag.ShouldBe(here.EarTag);
        animal.DateOnCph.ShouldBe(new DateOnly(2026, 3, 1));
        animal.Sex.ShouldBe("Female");
        animal.Breed.ShouldBe("AA");
        animal.BreedCode.ShouldBe("AA");
        animal.Status.ShouldBe("New");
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

        var animal = (await service.GetCattleForHoldingAsync(cph, null, TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        // CTS only adds to LIS's record: the animal stays pending until its passport is issued.
        animal.Status.ShouldBe("New");
        var error = animal.Errors.ShouldHaveSingleItem();
        error.ErrorCode.ShouldBe("CTWS192");
        error.ErrorText.ShouldBe("Ear tag already allocated");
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

        result.Select(c => c.EarTag).ShouldBe(["UK123456700001"]);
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

        result.ShouldHaveSingleItem();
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

        females.ShouldBe(["UK123456700001", "UK123456700003"]);
        byTag.ShouldBe(["UK123456700002"]);
        byBreed.ShouldBe(["UK123456700001", "UK123456700002"]);
        unfiltered.Count().ShouldBe(3);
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
        result.Count.ShouldBe(2);
        result.ShouldAllBe(b => b.CountyParishHolding == cph);

        var bundle1 = result.First(b => b.ClientReference == "ref1");
        bundle1.SubmittedBy.ShouldBe("user1");
        bundle1.Animals.Count.ShouldBe(2);

        var a1 = bundle1.Animals.First(a => a.EarTag == "UK123456700001");
        a1.Errors.Count.ShouldBe(2);
        a1.Errors.ShouldContain(e => e.ErrorCode == "ERR01" && e.ErrorText == "Test Error 1");
        a1.Errors.ShouldContain(e => e.ErrorCode == "ERR02" && e.ErrorText == "Test Error 2");

        var a2 = bundle1.Animals.First(a => a.EarTag == "UK123456700002");
        a2.Errors.ShouldBeEmpty();

        var bundle2 = result.First(b => b.ClientReference == "ref2");
        bundle2.SubmittedBy.ShouldBe("user2");
        bundle2.Animals.ShouldHaveSingleItem();
        bundle2.Animals[0].Errors.ShouldHaveSingleItem();
        bundle2.Animals[0].Errors[0].ErrorCode.ShouldBe("ERR03");
    }

    [Fact]
    public async Task GetBundlesForHoldingAsync_WhenNoBundles_ReturnsEmptyList()
    {
        // Act
        var result = await service.GetBundlesForHoldingAsync("00/000/0000");

        // Assert
        result.ShouldBeEmpty();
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

    private class TestDbContext(DbContextOptions<TestDbContext> options)
        : DbContext(options)
    {
        // The real mappings, on the in-memory provider, which assigns the IDs a Postgres identity column would.
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyCattleMappings();
    }
}
