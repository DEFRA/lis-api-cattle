// <copyright file="AnimalAndMovementErrorPersistenceTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using Defra.Livestock.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// The birth, current and death holdings of an animal are separate columns, and the errors LIS validation finds are
/// stored against the animal (animal_errors) or the journey (movement_errors), against the real schema (changelog 08).
/// </summary>
[Trait("Category", "Integration")]
public sealed class AnimalAndMovementErrorPersistenceTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-17T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task ADeadAnimal_KeepsItsBirthHoldingAndStoresWhereWhenAndWhyItDied()
    {
        var (animal, _) = await StoreAnimalWithBirthAsync("UK123456200001");

        await using (var db = postgres.CreateDbContext())
        {
            var stored = await db.Set<Animal>().SingleAsync(a => a.Id == animal.Id, TestContext.Current.CancellationToken);
            stored.RecordDeath(new DateOnly(2026, 12, 1), Now, "20/123/4567", "fallen stock");
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var check = postgres.CreateDbContext();
        var dead = await check.Set<Animal>().SingleAsync(a => a.Id == animal.Id, TestContext.Current.CancellationToken);
        dead.BirthCph.ShouldBe("10/081/1234");
        dead.CurrentCph.ShouldBeNull();
        dead.DeathCph.ShouldBe("20/123/4567");
        dead.DateOfDeath.ShouldBe(new DateOnly(2026, 12, 1));
        dead.DeathReason.ShouldBe("fallen stock");
    }

    [Fact]
    public async Task ErrorsAddedToAStoredAnimalAndJourney_AreInsertedWithTheApiSource()
    {
        var (animal, birth) = await StoreAnimalWithBirthAsync("UK123456200002");

        await using (var db = postgres.CreateDbContext())
        {
            var storedAnimal = await db.Set<Animal>().Include(a => a.Errors).SingleAsync(a => a.Id == animal.Id, TestContext.Current.CancellationToken);
            var storedJourney = await db.Set<Movement>().Include(m => m.Errors).SingleAsync(m => m.Id == birth.Id, TestContext.Current.CancellationToken);
            storedAnimal.AddError("CTWS203", "Application is late", Now).ShouldBeTrue();
            storedJourney.AddError("LISMOV003", "Animal is not on the holding", Now).ShouldBeTrue();
            storedJourney.AddError("LISMOV003", "Animal is not on the holding", Now).ShouldBeFalse();
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var check = postgres.CreateDbContext();
        var animalError = (await check.Set<Animal>().Include(a => a.Errors).SingleAsync(a => a.Id == animal.Id, TestContext.Current.CancellationToken)).Errors.ShouldHaveSingleItem();
        (animalError.ErrorCode, animalError.Source).ShouldBe(("CTWS203", ErrorSources.Api));
        var movementError = (await check.Set<Movement>().Include(m => m.Errors).SingleAsync(m => m.Id == birth.Id, TestContext.Current.CancellationToken)).Errors.ShouldHaveSingleItem();
        (movementError.ErrorCode, movementError.ErrorText, movementError.Source).ShouldBe(("LISMOV003", "Animal is not on the holding", ErrorSources.Api));
    }

    private async Task<(Animal Animal, Movement Birth)> StoreAnimalWithBirthAsync(string earTag)
    {
        var bundle = new Submission(Guid.NewGuid(), "REF-ERRORS", "10/081/1234", "integration-test");
        var submissionAnimal = bundle.AddAnimal(earTag, dateBirth: new DateOnly(2026, 11, 1));
        var animal = new Animal(submissionAnimal, earTag);
        animal.RecordBirth("10/081/1234", new DateOnly(2026, 11, 1), Now);
        var birth = Movement.Birth(animal, "10/081/1234", new DateOnly(2026, 11, 1), bundle, "integration-test", Now);

        await using var db = postgres.CreateDbContext();
        db.Set<Submission>().Add(bundle);
        db.Set<Animal>().Add(animal);
        db.Set<Movement>().Add(birth);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (animal, birth);
    }
}
