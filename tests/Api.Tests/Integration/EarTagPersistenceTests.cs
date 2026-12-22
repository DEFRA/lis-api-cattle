// <copyright file="EarTagPersistenceTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Services;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>
/// The ear tag mapping against the real eartag schema: status changes are recorded in eartag_history by the
/// trigger, with the reason and author, and two requests changing the same tag at once cannot both win.
/// </summary>
[Trait("Category", "Integration")]
public sealed class EarTagPersistenceTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Cph = "12/345/6789";

    [Fact]
    public async Task StatusChanges_AreRecordedInHistoryWithTheReasonAndAuthor()
    {
        var tag = await StoreAsync(new EarTag(NewTag(), Cph));

        await using (var db = postgres.CreateDbContext())
        {
            var service = new EarTagService(db, db);
            await service.CancelAsync(tag, "Lost", "keeper", TestContext.Current.CancellationToken);
            await service.ReinstateAsync(tag, "Cancelled in error", "officer", TestContext.Current.CancellationToken);
            await service.MarkUsedAsync(tag, "keeper", TestContext.Current.CancellationToken);
            await service.RecordDeathAsync(tag, null, "keeper", TestContext.Current.CancellationToken);
            await service.ResurrectAsync(tag, "Found alive", "officer", TestContext.Current.CancellationToken);
        }

        var history = await ReadHistoryAsync(tag);

        // Status ids: 1 NEW, 2 CANCELLED, 3 USED, 4 DEAD.
        Assert.Equal(
            [
                ((short?)null, (short)1, (string?)null, (string?)null),
                (1, 2, "Lost", "keeper"),
                (2, 1, "Cancelled in error", "officer"),
                (1, 3, null, "keeper"),
                (3, 4, null, "keeper"),
                (4, 3, "Found alive", "officer"),
            ],
            history);
    }

    [Fact]
    public async Task TheStatusLookup_MatchesTheEnum()
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("select id, code from eartag.status order by id", connection);
        var rows = new List<(short, string)>();
        await using (var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken))
        {
            while (await reader.ReadAsync(TestContext.Current.CancellationToken))
            {
                rows.Add((reader.GetInt16(0), reader.GetString(1)));
            }
        }

        Assert.Equal(Enum.GetValues<EarTagStatus>().Select(s => ((short)s, s.ToCode())), rows);
    }

    [Fact]
    public async Task APiecePerEar_IsStoredWithItsOrderDetailsAndReturnedInEarOrder()
    {
        var earTag = new EarTag(NewTag(), Cph);
        var ordered = new DateTimeOffset(2026, 8, 28, 14, 3, 2, TimeSpan.Zero);
        earTag.AddPiece(new EarTagPiece(2, orderType: EarTagOrderType.Conventional, orderDate: ordered, defraRef: "5445068"));
        earTag.AddPiece(new EarTagPiece(1, orderType: EarTagOrderType.Conventional, orderDate: ordered, defraRef: "5445067"));
        var tag = await StoreAsync(earTag);

        await using var db = postgres.CreateDbContext();
        var response = await new EarTagService(db, db).GetAsync(tag, TestContext.Current.CancellationToken);

        Assert.Equal([(short)1, (short)2], response.Pieces.Select(p => p.ForTag));
        Assert.All(response.Pieces, p => Assert.Equal("CONVENTIONAL", p.OrderType));
        Assert.All(response.Pieces, p => Assert.Equal(ordered, p.OrderDate));
    }

    [Fact]
    public async Task TwoPiecesForTheSameEar_AreRefusedByTheDatabase()
    {
        var tag = await StoreAsync(new EarTag(NewTag(), Cph));

        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            """
            insert into eartag.eartag_piece (eartag_id, for_tag)
            select id, 1 from eartag.eartag, generate_series(1, 2) where tag = @tag
            """,
            connection);
        command.Parameters.AddWithValue("tag", tag);

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
        Assert.Equal("eartag_piece_eartag_id_for_tag_unique", error.ConstraintName);
    }

    [Fact]
    public async Task AReplica_RaisesThatEarsReprintCountWithoutWritingHistory()
    {
        var earTag = new EarTag(NewTag(), Cph, EarTagStatus.Used);
        earTag.AddPiece(new EarTagPiece(1));
        earTag.AddPiece(new EarTagPiece(2));
        var tag = await StoreAsync(earTag);

        await using (var db = postgres.CreateDbContext())
        {
            var stored = await db.Set<EarTag>()
                .Include(t => t.Pieces)
                .SingleAsync(t => t.Tag == tag, TestContext.Current.CancellationToken);
            stored.RecordReplica(2, 1);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var check = postgres.CreateDbContext();
        var reloaded = await check.Set<EarTag>()
            .Include(t => t.Pieces)
            .SingleAsync(t => t.Tag == tag, TestContext.Current.CancellationToken);
        Assert.Equal(0, reloaded.Piece(1)!.ReprintCount);
        Assert.Equal(1, reloaded.Piece(2)!.ReprintCount);
        Assert.Single(await ReadHistoryAsync(tag));
    }

    [Fact]
    public async Task StatusFilter_IsTranslatedForPostgres()
    {
        var cph = $"{Random.Shared.Next(10, 99)}/{Random.Shared.Next(100, 999)}/{Random.Shared.Next(1000, 9999)}";
        var available = NewTag();
        await StoreAsync(new EarTag(available, cph));
        await StoreAsync(new EarTag(NewTag(), cph, EarTagStatus.Used));
        await StoreAsync(new EarTag(NewTag(), cph, EarTagStatus.Cancelled));

        await using var db = postgres.CreateDbContext();
        var result = await new EarTagService(db, db).GetForHoldingAsync(cph, "NEW", TestContext.Current.CancellationToken);

        Assert.Equal(available, Assert.Single(result).Tag);
    }

    [Fact]
    public async Task ConcurrentChangesToTheSameTag_TheSecondSaveIsRejected()
    {
        var tag = await StoreAsync(new EarTag(NewTag(), Cph));

        await using var first = postgres.CreateDbContext();
        await using var second = postgres.CreateDbContext();
        var firstCopy = await first.Set<EarTag>().SingleAsync(t => t.Tag == tag, TestContext.Current.CancellationToken);
        var secondCopy = await second.Set<EarTag>().SingleAsync(t => t.Tag == tag, TestContext.Current.CancellationToken);

        firstCopy.MarkUsed("keeper one");
        await first.SaveChangesAsync(TestContext.Current.CancellationToken);

        secondCopy.Cancel("Lost", "keeper two");
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
            () => second.SaveChangesAsync(TestContext.Current.CancellationToken));

        await using var check = postgres.CreateDbContext();
        var stored = await check.Set<EarTag>().SingleAsync(t => t.Tag == tag, TestContext.Current.CancellationToken);
        Assert.Equal(EarTagStatus.Used, stored.Status);
    }

    [Fact]
    public async Task CancellingAUsedTag_IsAConflictAndWritesNoHistory()
    {
        var tag = await StoreAsync(new EarTag(NewTag(), Cph, EarTagStatus.Used));

        await using (var db = postgres.CreateDbContext())
        {
            await Assert.ThrowsAsync<ConflictException>(
                () => new EarTagService(db, db).CancelAsync(tag, "Lost", "keeper", TestContext.Current.CancellationToken));
        }

        Assert.Single(await ReadHistoryAsync(tag));
    }

    private static string NewTag() => $"UK{Random.Shared.NextInt64(100_000_000_000, 999_999_999_999)}";

    private async Task<string> StoreAsync(EarTag earTag)
    {
        await using var db = postgres.CreateDbContext();
        db.Set<EarTag>().Add(earTag);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return earTag.Tag;
    }

    private async Task<List<(short? PreviousStatus, short Status, string? Reason, string? ChangedBy)>> ReadHistoryAsync(string tag)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            """
            select h.previous_status, h.status, h.reason, h.changed_by
            from eartag.eartag_history h
            join eartag.eartag t on t.id = h.eartag_id
            where t.tag = @tag
            order by h.created_at
            """,
            connection);
        command.Parameters.AddWithValue("tag", tag);

        var rows = new List<(short?, short, string?, string?)>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add((
                await reader.IsDBNullAsync(0, TestContext.Current.CancellationToken) ? null : reader.GetInt16(0),
                reader.GetInt16(1),
                await reader.IsDBNullAsync(2, TestContext.Current.CancellationToken) ? null : reader.GetString(2),
                await reader.IsDBNullAsync(3, TestContext.Current.CancellationToken) ? null : reader.GetString(3)));
        }

        return rows;
    }
}
