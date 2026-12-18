// <copyright file="AnimalStatusHistoryPersistenceTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Api.Tests.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

[Trait("Category", "Integration")]
public sealed class AnimalStatusHistoryPersistenceTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task TheHistory_RecordsTheStatusAnAnimalWasCreatedIn_AndEachChange_WithWhoAndWhy()
    {
        var earTag = await RegisterAsync();

        await ChangeAsync(earTag, a => a.StartProcessing("lis", DateTimeOffset.UtcNow));
        await ChangeAsync(earTag, a => a.Activate("lis", DateTimeOffset.UtcNow, reason: "passport issued"));
        await ChangeAsync(earTag, a => a.Suspend("TB test overdue", "officer", DateTimeOffset.UtcNow));
        await ChangeAsync(earTag, a => a.Unsuspend("officer", DateTimeOffset.UtcNow, reason: "test completed"));
        await ChangeAsync(earTag, a => a.Suspend("movement under investigation", "officer", DateTimeOffset.UtcNow));

        Assert.Equal(
            [
                ((short?)null, AnimalStatus.NewId, (string?)null, "test user"),
                (AnimalStatus.NewId, AnimalStatus.ProcessingId, null, "lis"),
                (AnimalStatus.ProcessingId, AnimalStatus.ActiveId, "passport issued", "lis"),
                (AnimalStatus.ActiveId, AnimalStatus.SuspendedId, "TB test overdue", "officer"),
                (AnimalStatus.SuspendedId, AnimalStatus.ActiveId, "test completed", "officer"),
                (AnimalStatus.ActiveId, AnimalStatus.SuspendedId, "movement under investigation", "officer"),
            ],
            (await HistoryAsync(earTag)).Select(h => (h.PreviousStatusId, h.StatusId, h.Reason, h.ChangedBy)));
    }

    [Fact]
    public async Task TheHistory_IsNotWritten_WhenTheAnimalChangesButItsStatusDoesNot()
    {
        var earTag = await RegisterAsync();

        await ChangeAsync(earTag, a => a.PlaceOnHolding("10/081/9999", new DateOnly(2026, 3, 1), DateTimeOffset.UtcNow));

        Assert.Single(await HistoryAsync(earTag));
    }

    [Fact]
    public async Task TheHistory_CannotBeWrittenDirectly()
    {
        var earTag = await RegisterAsync();

        await using var db = postgres.CreateDbContext();
        var refused = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"""
            insert into cattle.animal_status_history (animal_id, status_id)
            select id, 4 from cattle.animal where ear_tag = {earTag}
            """,
            TestContext.Current.CancellationToken));

        Assert.Contains("maintained automatically", refused.MessageText, StringComparison.Ordinal);
    }

    private async Task<string> RegisterAsync()
    {
        var message = RegistrationBundleHandlerTests.Message();
        await using var db = postgres.CreateRetryingDbContext();
        await new RegistrationBundleHandler(db, TimeProvider.System, NullLogger<RegistrationBundleHandler>.Instance)
            .HandleAsync(message, TestContext.Current.CancellationToken);
        return CtsFormat.EarTag(message.Bundle.Animals[0].EarTag)!;
    }

    private async Task ChangeAsync(string earTag, Action<Animal> change)
    {
        await using var db = postgres.CreateDbContext();
        var animal = await db.Set<Animal>().FindByEarTagAsync(earTag, TestContext.Current.CancellationToken);
        change(animal!);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<List<AnimalStatusHistory>> HistoryAsync(string earTag)
    {
        await using var db = postgres.CreateDbContext();
        var animal = await db.Set<Animal>().AsNoTracking().FindByEarTagAsync(earTag, TestContext.Current.CancellationToken);
        return await db.Set<AnimalStatusHistory>()
            .Where(h => h.AnimalId == animal!.Id)
            .OrderBy(h => h.Id)
            .ToListAsync(TestContext.Current.CancellationToken);
    }
}
