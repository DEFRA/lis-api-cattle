// <copyright file="AnimalLineagePersistenceTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using System.Globalization;
using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Services;
using Defra.Livestock.Api.Tests.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

[Trait("Category", "Integration")]
public sealed class AnimalLineagePersistenceTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task ACalf_IsLinkedToParentsLisHolds_AndAParentRegisteredLater_IsLinkedThen()
    {
        var dam = await RegisterAsync(NewTag());
        var sireTag = NewTag();
        var calf = await RegisterAsync(NewTag(), damTag: dam, sireTag: sireTag, sireName: "Example sire");

        var parents = await RelationshipsOfAsync(calf);
        Assert.Equal(await IdOfAsync(dam), parents[RelationshipType.GeneticDamId].RelatedAnimalId);
        Assert.Null(parents[RelationshipType.SireId].RelatedAnimalId); // not registered yet
        Assert.Equal((sireTag, "Example sire"), (parents[RelationshipType.SireId].RelatedEarTag, parents[RelationshipType.SireId].RelatedName));

        await RegisterAsync(sireTag);

        Assert.Equal(await IdOfAsync(sireTag), (await RelationshipsOfAsync(calf))[RelationshipType.SireId].RelatedAnimalId);
    }

    [Fact]
    public async Task ADamAndHerCalfInOneBundle_AreLinked()
    {
        var damTag = NewTag();
        var calfTag = NewTag();
        var message = RegistrationBundleHandlerTests.Message(animals: 2);
        message.Bundle.Animals[0] = Animal(calfTag, damTag);
        message.Bundle.Animals[1] = Animal(damTag, NewTag());

        await HandleAsync(message);

        Assert.Equal(await IdOfAsync(damTag), (await RelationshipsOfAsync(calfTag))[RelationshipType.GeneticDamId].RelatedAnimalId);
    }

    [Fact]
    public async Task ACalfDeclaringADamsOldTag_IsLinkedToHer_AndFoundAmongHerCalvesByHerCurrentTag()
    {
        var dam = await RegisterAsync(NewTag());
        var oldTag = "IE" + Random.Shared.NextInt64(100_000_000_000, 1_000_000_000_000).ToString(CultureInfo.InvariantCulture);
        await AddClosedIdentityAsync(dam, oldTag);

        var calf = await RegisterAsync(NewTag(), damTag: oldTag);

        await using var db = postgres.CreateDbContext();
        var calves = await db.Set<Animal>().AsNoTracking().FindCalvesOfDamAsync(dam, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal([calf], calves.Select(c => c.EarTag));
    }

    [Fact]
    public async Task TheCalvesOfADamOrSire_AreFoundByTag_WhetherOrNotLisHoldsTheParent()
    {
        var dam = await RegisterAsync(NewTag());
        var surrogate = await RegisterAsync(NewTag());
        var unknownSire = NewTag();
        var first = await RegisterAsync(NewTag(), damTag: dam, sireTag: unknownSire, born: new DateOnly(2026, 1, 1));
        var second = await RegisterAsync(NewTag(), damTag: dam, born: new DateOnly(2026, 2, 1));
        var carried = await RegisterAsync(NewTag(), damTag: NewTag(), surrogateTag: dam, sireTag: unknownSire, born: new DateOnly(2026, 3, 1));
        await RegisterAsync(NewTag(), damTag: NewTag(), surrogateTag: surrogate);

        await using var db = postgres.CreateDbContext();
        var animals = db.Set<Animal>().AsNoTracking();
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal([first, second], (await animals.FindCalvesOfDamAsync(dam, cancellationToken: ct)).Select(c => c.EarTag));
        Assert.Equal([first, second, carried], (await animals.FindCalvesOfDamAsync(dam, includeSurrogate: true, ct)).Select(c => c.EarTag));
        Assert.Equal([first, carried], (await animals.FindCalvesOfSireAsync(unknownSire, ct)).Select(c => c.EarTag));
        Assert.Empty(await animals.FindCalvesOfSireAsync(dam, ct));
        Assert.Empty(await animals.FindCalvesOfDamAsync(NewTag(), cancellationToken: ct));
    }

    [Fact]
    public async Task TheCattleDetails_ListACowsCalves_WhetherSheIsTheirGeneticDamOrCarriedThem()
    {
        var cow = await RegisterAsync(NewTag(), born: new DateOnly(2020, 4, 1));
        var carried = await RegisterAsync(NewTag(), damTag: NewTag(), surrogateTag: cow, born: new DateOnly(2026, 3, 20));
        var own = await RegisterAsync(NewTag(), damTag: cow, born: new DateOnly(2025, 1, 15));
        await RegisterAsync(NewTag(), damTag: NewTag(), sireTag: cow);

        await using var db = postgres.CreateDbContext();
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
        var details = await new CattleService(db, clock).GetCattleDetailsAsync(cow, TestContext.Current.CancellationToken);

        Assert.Equal(
            [(own, 23, "Female", "New", "genetic"), (carried, 8, "Female", "New", "surrogate")],
            details.Calves.Select(c => (c.EarTag, c.AgeInMonths!.Value, c.Sex!, c.Status!, c.DamType)));
    }

    [Fact]
    public async Task TheAncestryTrace_GoesBackThroughTheGenerations_EndingEachBranchWhereLisHoldsNoParent()
    {
        var grandDamsDam = NewTag();
        var grandDam = await RegisterAsync(NewTag(), damTag: grandDamsDam);
        var grandSire = await RegisterAsync(NewTag());
        var dam = await RegisterAsync(NewTag(), damTag: grandDam, sireTag: grandSire);
        var surrogate = NewTag();
        var calf = await RegisterAsync(NewTag(), damTag: dam, surrogateTag: surrogate, sireName: "AI bull");

        await using var db = postgres.CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var trace = await db.TraceAncestryAsync(calf, cancellationToken: ct);

        Assert.NotNull(trace);
        Assert.Equal(
            [
                (1, RelationshipType.GeneticDamId, dam, true),
                (1, RelationshipType.SireId, (string?)null, false),
                (2, RelationshipType.GeneticDamId, grandDam, true),
                (2, RelationshipType.SireId, grandSire, true),
                (3, RelationshipType.GeneticDamId, grandDamsDam, false),
            ],
            trace.Select(e => (e.Generation, e.RelationshipTypeId, e.RelatedEarTag, e.RelatedAnimalId is not null)));
        Assert.Equal("AI bull", trace[1].RelatedName);
        Assert.Equal(dam, trace[0].RelatedCurrentEarTag);

        Assert.Equal(2, (await db.TraceAncestryAsync(calf, generations: 1, includeSurrogates: true, cancellationToken: ct))!
            .Count(e => e.RelationshipTypeId == RelationshipType.GeneticDamId || e.RelationshipTypeId == RelationshipType.SurrogateDamId));
        Assert.Equal(2, (await db.TraceAncestryAsync(calf, generations: 1, cancellationToken: ct))!.Count);
        Assert.Null(await db.TraceAncestryAsync(NewTag(), cancellationToken: ct));
    }

    [Fact]
    public async Task TheAncestryTrace_StopsAtALoopInTheRecords()
    {
        var dam = await RegisterAsync(NewTag());
        var calf = await RegisterAsync(NewTag(), damTag: dam);

        // Bad data: the dam recorded as the calf's calf.
        await using var db = postgres.CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        await db.Database.ExecuteSqlAsync(
            $"""
            insert into cattle.animal_relationship (animal_id, relationship_type_id, related_ear_tag, related_animal_id)
            select d.id, 1, c.ear_tag, c.id from cattle.animal d, cattle.animal c where d.ear_tag = {dam} and c.ear_tag = {calf}
            """,
            ct);

        var trace = await db.TraceAncestryAsync(calf, cancellationToken: ct);

        Assert.Equal([(1, dam), (2, calf)], trace!.Select(e => (e.Generation, e.RelatedEarTag!)));
    }

    private static string NewTag() =>
        string.Create(CultureInfo.InvariantCulture, $"UK{Random.Shared.NextInt64(100_000_000_000, 1_000_000_000_000)}");

    private static AnimalRegistrationRequest Animal(
        string earTag,
        string? damTag = null,
        string? surrogateTag = null,
        string? sireTag = null,
        string? sireName = null,
        DateOnly? born = null) => new()
        {
            EarTag = earTag,
            DateOfBirth = born ?? new DateOnly(2026, 2, 1),
            Sex = "female",
            Breed = "AA",
            Dam = new DamRegistrationRequest
            {
                Type = surrogateTag is null ? "natural" : "surrogate",
                GeneticDamEarTag = damTag ?? string.Empty,
                SurrogateDamEarTag = surrogateTag ?? string.Empty,
            },
            Sire = sireTag is null && sireName is null ? null : new SireRegistrationRequest { EarTag = sireTag, Name = sireName },
        };

    private async Task<string> RegisterAsync(
        string earTag,
        string? damTag = null,
        string? surrogateTag = null,
        string? sireTag = null,
        string? sireName = null,
        DateOnly? born = null)
    {
        var message = RegistrationBundleHandlerTests.Message();
        message.Bundle.Animals[0] = Animal(earTag, damTag, surrogateTag, sireTag, sireName, born);
        await HandleAsync(message);
        return CtsFormat.EarTag(earTag)!;
    }

    private async Task HandleAsync(RegistrationBundleMessage message)
    {
        await using var db = postgres.CreateRetryingDbContext();
        var outcome = await new RegistrationBundleHandler(db, TimeProvider.System, NullLogger<RegistrationBundleHandler>.Instance)
            .HandleAsync(message, TestContext.Current.CancellationToken);
        Assert.Equal(RegistrationBundleOutcome.Stored, outcome);
    }

    private async Task<long> IdOfAsync(string earTag)
    {
        await using var db = postgres.CreateDbContext();
        return (await db.Set<Animal>().AsNoTracking().FindByEarTagAsync(earTag, TestContext.Current.CancellationToken))!.Id;
    }

    private async Task<Dictionary<short, AnimalRelationship>> RelationshipsOfAsync(string earTag)
    {
        await using var db = postgres.CreateDbContext();
        var animal = await db.Set<Animal>().AsNoTracking().Include(a => a.Relationships)
            .FindByEarTagAsync(earTag, TestContext.Current.CancellationToken);
        return animal!.Relationships.ToDictionary(r => r.RelationshipTypeId);
    }

    // There is no retag yet, so the old tag an animal was known by is written directly: valid until it was registered.
    private async Task AddClosedIdentityAsync(string currentTag, string oldTag)
    {
        await using var db = postgres.CreateDbContext();
        await db.Database.ExecuteSqlAsync(
            $"""
            insert into cattle.animal_identity (animal_id, identity_type_id, ear_tag, valid_from, valid_to)
            select a.id, 2, {oldTag}, i.valid_from, i.valid_from
            from cattle.animal a
                   join cattle.animal_identity i on i.animal_id = a.id and i.valid_to is null
            where a.ear_tag = {currentTag}
            """,
            TestContext.Current.CancellationToken);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
