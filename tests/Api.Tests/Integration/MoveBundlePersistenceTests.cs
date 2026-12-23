// <copyright file="MoveBundlePersistenceTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Data.Locking;
using Defra.Livestock.Api.Messaging.Move;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Tests.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using MoveBundleHandler = Defra.Livestock.Api.Messaging.Move.MoveBundleHandler;
using RegistrationBundleHandler = Defra.Livestock.Api.Messaging.Registration.RegistrationBundleHandler;

/// <summary>
/// LREG-1061 against the real schema (changelog 08): a registered animal is moved buyer-first, then the seller
/// confirms, then it dies. Checks the constraints accept each state, the animal rows are locked with real SQL, and the
/// trigger records each side's status changes in movement_history.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MoveBundlePersistenceTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Farm = "10/081/1234";
    private const string Buyer = "20/202/2020";
    private const string Abattoir = "30/303/3030";

    [Fact]
    public async Task AnAnimalIsBornMovedBuyerFirstConfirmedByTheSellerThenDies_AndEverySideChangeIsInTheHistory()
    {
        var registration = RegistrationBundleHandlerTests.Message(animals: 1);
        var earTag = registration.Bundle.Animals[0].EarTag;
        await using (var db = postgres.CreateRetryingDbContext())
        {
            await new RegistrationBundleHandler(db, TimeProvider.System, NullLogger<RegistrationBundleHandler>.Instance)
                .HandleAsync(registration, TestContext.Current.CancellationToken);
        }

        (await MoveAsync(Buyer, "on", earTag, "buyer")).ShouldBe(MoveBundleOutcome.Applied);
        (await MoveAsync(Farm, "off", earTag, "seller")).ShouldBe(MoveBundleOutcome.Applied);
        (await MoveAsync(Buyer, "off", earTag, "buyer", reason: "death")).ShouldBe(MoveBundleOutcome.Applied);
        (await MoveAsync(Abattoir, "on", earTag, "abattoir")).ShouldBe(MoveBundleOutcome.Applied);

        await using var check = postgres.CreateDbContext();
        var animal = await check.Set<Animal>().SingleAsync(a => a.EarTag == CtsFormat.EarTag(earTag), TestContext.Current.CancellationToken);
        animal.IsDead.ShouldBeTrue();
        animal.CurrentCph.ShouldBeNull();

        var journeys = await check.Set<Movement>().Where(m => m.AnimalId == animal.Id).OrderBy(m => m.CreatedAt)
            .ToListAsync(TestContext.Current.CancellationToken);
        journeys.Select(j => j.Reason).ShouldBe([MovementReasons.Birth, MovementReasons.Move, MovementReasons.Death]);
        foreach (var j in journeys.Skip(1))
        {
            j.OffStatus.ShouldBe(MovementSideStatuses.Confirmed);
            j.OnStatus.ShouldBe(MovementSideStatuses.Confirmed);
        }

        journeys[1].OffConfirmedBy.ShouldBe("seller");
        journeys[1].OnConfirmedBy.ShouldBe("buyer");

        var history = await HistoryAsync(journeys[1].Id);
        history.ShouldBe([("off", null, "expected", "buyer"), ("on", null, "confirmed", "buyer"), ("off", "expected", "confirmed", "seller")]);
    }

    [Fact]
    public async Task TwoBundlesMovingTheSameAnimalAtOnce_AreAppliedOneAfterTheOther()
    {
        var registration = RegistrationBundleHandlerTests.Message(animals: 1);
        var earTag = registration.Bundle.Animals[0].EarTag;
        await using (var db = postgres.CreateRetryingDbContext())
        {
            await new RegistrationBundleHandler(db, TimeProvider.System, NullLogger<RegistrationBundleHandler>.Instance)
                .HandleAsync(registration, TestContext.Current.CancellationToken);
        }

        // Both report the animal off the farm; only one can succeed, because the second sees it already off.
        var outcomes = await Task.WhenAll(MoveAsync(Farm, "off", earTag, "a"), MoveAsync(Farm, "off", earTag, "b"));

        outcomes.ShouldContain(MoveBundleOutcome.Applied);
        outcomes.ShouldContain(MoveBundleOutcome.AllRejected);
        await using var check = postgres.CreateDbContext();
        var animalId = await check.Set<Animal>().Where(a => a.EarTag == CtsFormat.EarTag(earTag)).Select(a => a.Id)
            .SingleAsync(TestContext.Current.CancellationToken);
        (await check.Set<Movement>().CountAsync(m => m.AnimalId == animalId && m.Reason == MovementReasons.Move, TestContext.Current.CancellationToken)).ShouldBe(1);
    }

    private async Task<MoveBundleOutcome> MoveAsync(string cph, string direction, string earTag, string by, string? reason = null)
    {
        await using var db = postgres.CreateRetryingDbContext();
        var handler = new MoveBundleHandler(db, new PostgresAnimalLocker(), TimeProvider.System, NullLogger<MoveBundleHandler>.Instance);
        return await handler.HandleAsync(
            new MoveBundleMessage
            {
                SubmissionId = Guid.NewGuid(),
                CorrelationId = "corr-1061",
                AcceptedAt = DateTimeOffset.UtcNow,
                Bundle = new MoveBundleRequest
                {
                    ClientReference = "MOV-1061",
                    Holding = new HoldingRequest { Cph = cph },
                    SubmittedBy = by,
                    Direction = direction,
                    Reason = reason,
                    Animals = [new AnimalMoveRequest { EarTag = earTag, DateOfMove = new DateOnly(2026, 11, 1) }],
                },
            },
            TestContext.Current.CancellationToken);
    }

    private async Task<List<(string Side, string? Previous, string Status, string By)>> HistoryAsync(long movementId)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            "select side, previous_status, status, changed_by from movement.movement_history where movement_id = @id order by changed_at, side",
            connection);
        command.Parameters.AddWithValue("id", movementId);

        var rows = new List<(string, string?, string, string)>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetString(2), reader.GetString(3)));
        }

        return rows;
    }
}
