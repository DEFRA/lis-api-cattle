// <copyright file="CattleLookupPersistenceTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Api.Tests.Messaging;
using Defra.Livestock.Api.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

[Trait("Category", "Integration")]
public sealed class CattleLookupPersistenceTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task TheChangelog_LoadsTheSexesTheCtsBreedsAndTheAnimalStatuses()
    {
        await using var db = postgres.CreateDbContext();

        (await db.Set<Sex>().OrderBy(s => s.Id).ToListAsync(TestContext.Current.CancellationToken)).Select(s => (s.Id, s.Description)).ShouldBe([(Sex.UnknownId, "Unknown"), (Sex.MaleId, "Male"), (Sex.FemaleId, "Female")]);
        (await db.Set<Breed>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(279);
        (await db.Set<AnimalStatus>().OrderBy(s => s.Id).ToListAsync(TestContext.Current.CancellationToken)).Select(s => (s.Id, s.Code)).ShouldBe([(AnimalStatus.UnknownId, "UNKNOWN"), (AnimalStatus.NewId, "NEW"), (AnimalStatus.ProcessingId, "PROCESSING"), (AnimalStatus.ActiveId, "ACTIVE"), (AnimalStatus.SuspendedId, "SUSPENDED")]);

        var angus = await db.Set<Breed>().SingleAsync(b => b.Code == "AA", TestContext.Current.CancellationToken);
        (angus.Id, angus.Description, angus.IsDairy, angus.IsAvailable).ShouldBe((1, "Aberdeen Angus", false, true));
        var friesian = await db.Set<Breed>().SingleAsync(b => b.Code == "FR", TestContext.Current.CancellationToken);
        (friesian.IsDairy, friesian.IsAvailable).ShouldBe((true, false));
        (await db.Set<Breed>().SingleAsync(b => b.Code == "BA", TestContext.Current.CancellationToken)).Description.ShouldBe("Blonde d'Aquitaine");
    }

    [Fact]
    public async Task ARegistration_StoresTheBreedAndSexAsReferences_AndAnUnknownBreedAsAnErrorWithItsCode()
    {
        var message = RegistrationBundleHandlerTests.Message(animals: 2);
        message.Bundle.Animals[1].Breed = "ZZZ";

        await using (var db = postgres.CreateRetryingDbContext())
        {
            await new RegistrationBundleHandler(db, TimeProvider.System, NullLogger<RegistrationBundleHandler>.Instance)
                .HandleAsync(message, TestContext.Current.CancellationToken);
        }

        await using var check = postgres.CreateDbContext();
        var animals = await check.Set<Animal>()
            .Include(a => a.Breed)
            .Include(a => a.Sex)
            .Include(a => a.Errors)
            .Where(a => a.Submission!.Reference == message.SubmissionId)
            .OrderBy(a => a.BreedId == null)
            .AsSplitQuery()
            .ToListAsync(TestContext.Current.CancellationToken);

        animals.Count.ShouldBe(2);
        (animals[0].Breed?.Code, animals[0].Sex?.Description).ShouldBe(("AA", "Female"));
        animals[0].Errors.ShouldBeEmpty();
        animals[1].Breed.ShouldBeNull();
        var error = animals[1].Errors.ShouldHaveSingleItem();
        (error.ErrorCode, error.InvalidValue).ShouldBe((ValidationRuleCodes.Ctws014, "ZZZ"));
    }
}
