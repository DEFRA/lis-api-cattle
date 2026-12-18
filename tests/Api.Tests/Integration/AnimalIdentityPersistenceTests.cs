// <copyright file="AnimalIdentityPersistenceTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Data.Locking;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Api.Tests.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

[Trait("Category", "Integration")]
public sealed class AnimalIdentityPersistenceTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task TheChangelog_LoadsTheIdentityTypes()
    {
        await using var db = postgres.CreateDbContext();

        Assert.Equal(
            [(IdentityType.UkId, "UK"), (IdentityType.ForeignId, "FOREIGN")],
            (await db.Set<IdentityType>().OrderBy(t => t.Id).ToListAsync(TestContext.Current.CancellationToken)).Select(t => (t.Id, t.Code)));
    }

    [Fact]
    public async Task ARegistration_GivesEachAnimalOneCurrentIdentity_LinkedToTheIssuedTagWhenLisIssuedIt()
    {
        var message = RegistrationBundleHandlerTests.Message(animals: 2);
        var issued = new EarTag(message.Bundle.Animals[0].EarTag, message.Bundle.Holding.Cph);
        await using (var db = postgres.CreateDbContext())
        {
            db.Add(issued);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await RegisterAsync(message);

        await using var check = postgres.CreateDbContext();
        var animals = await check.Set<Animal>()
            .Include(a => a.Identities)
            .Where(a => a.Submission!.Reference == message.SubmissionId)
            .OrderBy(a => a.EarTag)
            .AsSplitQuery()
            .ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, animals.Count);
        foreach (var (animal, requested) in animals.Zip(message.Bundle.Animals))
        {
            var identity = Assert.Single(animal.Identities);
            Assert.True(identity.IsCurrent);
            Assert.Equal(animal.EarTag, identity.EarTag);
            Assert.Equal(IdentityType.UkId, identity.IdentityTypeId);
            Assert.Equal(requested.DateOfBirth, identity.ValidFrom);
        }

        Assert.Equal(issued.Id, animals[0].Identities.Single().EarTagId);
        Assert.Null(animals[1].Identities.Single().EarTagId); // not on the issued list, so recorded unlinked
    }

    [Fact]
    public async Task TheFinder_FindsAnAnimalByAnyOfItsTags_AndTheLockerLocksIt()
    {
        var message = RegistrationBundleHandlerTests.Message();
        await RegisterAsync(message);
        var current = CtsFormat.EarTag(message.Bundle.Animals[0].EarTag)!;
        var foreign = "IE" + Random.Shared.NextInt64(100_000_000_000, 1_000_000_000_000).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await AddClosedIdentityAsync(current, foreign);

        await using var db = postgres.CreateRetryingDbContext();
        var byOldTag = await db.Set<Animal>().AsNoTracking().FindByEarTagAsync(foreign, TestContext.Current.CancellationToken);
        var byCurrentTag = await db.Set<Animal>().AsNoTracking().FindByEarTagAsync(message.Bundle.Animals[0].EarTag, TestContext.Current.CancellationToken);
        var both = await db.Set<Animal>().AsNoTracking().FindByEarTagsAsync([foreign, current, "UK999999999999"], TestContext.Current.CancellationToken);

        Assert.NotNull(byOldTag);
        Assert.Equal(current, byOldTag.EarTag);
        Assert.Equal(byOldTag.Id, byCurrentTag?.Id);
        Assert.Equal([foreign, current], both.Keys.Order(StringComparer.Ordinal));
        Assert.All(both.Values, a => Assert.Equal(byOldTag.Id, a.Id));
        Assert.Equal(IdentityType.ForeignId, byOldTag.Identities.Single(i => i.EarTag == foreign).IdentityTypeId);

        // Locked by its old tag: another connection cannot take the animal row while the lock is held.
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var animalLock = await new PostgresAnimalLocker().LockAsync(db, [foreign], TestContext.Current.CancellationToken);
            await using var other = postgres.CreateDbContext();
            var blocked = await Assert.ThrowsAnyAsync<Exception>(() => other.Database
                .SqlQuery<long>($"select id as \"Value\" from cattle.animal where id = {byOldTag.Id} for update nowait")
                .ToListAsync(TestContext.Current.CancellationToken));
            Assert.Equal(PostgresErrorCodes.LockNotAvailable, Assert.IsType<PostgresException>(blocked.GetBaseException()).SqlState);
            await animalLock.CommitAsync(TestContext.Current.CancellationToken);
        });
    }

    [Fact]
    public async Task TheDatabase_AllowsOneCurrentIdentityPerAnimal_AndATagOnOneAnimalOnly()
    {
        var first = RegistrationBundleHandlerTests.Message();
        var second = RegistrationBundleHandlerTests.Message();
        await RegisterAsync(first);
        await RegisterAsync(second);
        var firstTag = CtsFormat.EarTag(first.Bundle.Animals[0].EarTag)!;
        var secondTag = CtsFormat.EarTag(second.Bundle.Animals[0].EarTag)!;

        await using var db = postgres.CreateDbContext();
        var secondCurrent = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"""
            insert into cattle.animal_identity (animal_id, identity_type_id, ear_tag, valid_from)
            select id, 2, 'FR1234567890', current_date from cattle.animal where ear_tag = {firstTag}
            """,
            TestContext.Current.CancellationToken));
        Assert.Equal("animal_identity_current_unique", secondCurrent.ConstraintName);

        var reused = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"""
            insert into cattle.animal_identity (animal_id, identity_type_id, ear_tag, valid_from, valid_to)
            select id, 1, {firstTag}, current_date - 1, current_date from cattle.animal where ear_tag = {secondTag}
            """,
            TestContext.Current.CancellationToken));
        Assert.Equal("animal_identity_ear_tag_unique", reused.ConstraintName);
    }

    private async Task RegisterAsync(RegistrationBundleMessage message)
    {
        await using var db = postgres.CreateRetryingDbContext();
        await new RegistrationBundleHandler(db, TimeProvider.System, NullLogger<RegistrationBundleHandler>.Instance)
            .HandleAsync(message, TestContext.Current.CancellationToken);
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
}
