// <copyright file="LuisTagImporterTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Luis;
using Defra.Livestock.Api.Tests.Luis;
using Defra.Livestock.Integrations.Luis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// The LUIS import against the real eartag schema: lookups added once, a tag number with a piece per ear, the status
/// rules, and that importing the same records again changes nothing.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LuisTagImporterTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task New_AddsTheTagNumberWithAPiecePerEarAndItsLookups()
    {
        var tag = LuisSamples.NewTag();

        var summary = await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 2));

        Assert.Equal(new LuisImportSummary(1, 2, 0, 0, 0, 0), summary);
        var stored = await LoadAsync(tag);
        Assert.Equal(EarTagStatus.New, stored.Status);
        Assert.Equal("01/001/0003", stored.Cph);
        Assert.Equal("240001", stored.Herd);
        Assert.Equal("LUIS", stored.StatusChangedBy);
        Assert.Equal("UK", await CodeAsync("country", stored.CountryId));
        Assert.Equal("Yellow", await CodeAsync("colour", stored.ColourId));
        Assert.Equal([(short)1, (short)2], stored.Pieces.Select(p => p.ForTag).Order());
        Assert.All(stored.Pieces, p => Assert.Equal(EarTagOrderType.Conventional, p.OrderType));
        Assert.All(stored.Pieces, p => Assert.Equal(new DateTimeOffset(2026, 8, 28, 14, 3, 2, TimeSpan.Zero), p.OrderDate));
        Assert.Equal("1085", await ScalarAsync<string>("select external_id from eartag.tag_specification where id = @id", stored.Piece(1)!.TagSpecificationId));
        Assert.Equal("1086", await ScalarAsync<string>("select external_id from eartag.tag_specification where id = @id", stored.Piece(2)!.TagSpecificationId));
        Assert.Equal("33", await ScalarAsync<string>("select external_id from eartag.manufacturer where id = @id", stored.Piece(1)!.ManufacturerId));
        const string specification = "select s.name || '|' || s.tag_class || '|' || m.external_id from eartag.tag_specification s "
            + "join eartag.manufacturer m on m.id = s.manufacturer_id where s.id = @id";
        Assert.Equal("Ultra Junior Visual|Flag|33", await ScalarAsync<string>(specification, stored.Piece(1)!.TagSpecificationId));
    }

    [Fact]
    public async Task ImportingTheSameRecordsAgain_ChangesNothing()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 2));
        var lookups = await LookupCountsAsync();

        var summary = await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 2));

        Assert.Equal(new LuisImportSummary(0, 0, 0, 0, 2, 0), summary);
        Assert.Equal(2, (await LoadAsync(tag)).Pieces.Count);
        Assert.Equal(lookups, await LookupCountsAsync());
        Assert.Equal(1, await HistoryCountAsync(tag));
    }

    [Fact]
    public async Task New_ForATagLisHasCancelled_LeavesItsStatusAndAddsAMissingEar()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1));
        await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled"));

        var summary = await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 2));

        Assert.Equal(new LuisImportSummary(0, 1, 0, 0, 1, 0), summary);
        var stored = await LoadAsync(tag);
        Assert.Equal(EarTagStatus.Cancelled, stored.Status);
        Assert.Equal(2, stored.Pieces.Count);
    }

    [Fact]
    public async Task Cancelled_CancelsTheTagNumberOnce_ForBothEars()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 2));

        var summary = await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled"), LuisSamples.Record(tag, 2, "CANCELLED"));

        Assert.Equal(new LuisImportSummary(0, 0, 1, 0, 1, 0), summary);
        var stored = await LoadAsync(tag);
        Assert.Equal(EarTagStatus.Cancelled, stored.Status);
        Assert.Equal(LuisTagImporter.CancelReason, stored.StatusReason);
        Assert.Equal(LuisTagImporter.ChangedBy, stored.StatusChangedBy);
        Assert.Equal(2, await HistoryCountAsync(tag));
    }

    [Fact]
    public async Task NewThenCancelledInOneMessage_AddsTheTagAndCancelsIt()
    {
        var tag = LuisSamples.NewTag();

        var summary = await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 1, "Cancelled"));

        Assert.Equal(new LuisImportSummary(1, 1, 1, 0, 0, 0), summary);
        Assert.Equal(EarTagStatus.Cancelled, (await LoadAsync(tag)).Status);
    }

    [Fact]
    public async Task Cancelled_ForATagLisDoesNotHave_AddsItCancelledWithItsEars()
    {
        var tag = LuisSamples.NewTag();

        var summary = await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled"), LuisSamples.Record(tag, 2, "Cancelled"));

        Assert.Equal(new LuisImportSummary(1, 2, 1, 0, 0, 0), summary);
        var stored = await LoadAsync(tag);
        Assert.Equal(EarTagStatus.Cancelled, stored.Status);
        Assert.Equal(LuisTagImporter.CancelReason, stored.StatusReason);
        Assert.Equal(LuisTagImporter.ChangedBy, stored.StatusChangedBy);
        Assert.Equal([1, 2], stored.Pieces.Select(p => (int)p.ForTag).Order());
        Assert.Equal("CANCELLED", await HistoryStatusesAsync(tag));
    }

    [Fact]
    public async Task Cancelled_ForATagLisDoesNotHave_ThenItsNewRecords_LeavesItCancelled()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled"), LuisSamples.Record(tag, 2, "Cancelled"));

        var again = await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled"), LuisSamples.Record(tag, 2, "Cancelled"));
        var history = await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 2));

        Assert.Equal(new LuisImportSummary(0, 0, 0, 0, 2, 0), again);
        Assert.Equal(new LuisImportSummary(0, 0, 0, 0, 2, 0), history);
        Assert.Equal(EarTagStatus.Cancelled, (await LoadAsync(tag)).Status);
        Assert.Equal("CANCELLED", await HistoryStatusesAsync(tag));
    }

    [Fact]
    public async Task Cancelled_ForATagLisDoesNotHave_WithoutAValidCph_IsRejected()
    {
        var tag = LuisSamples.NewTag();

        var summary = await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled", cph: "1/1/1"));

        Assert.Equal(new LuisImportSummary(0, 0, 0, 0, 0, 1), summary);
        Assert.Equal(0, await ScalarAsync<long>("select count(*) from eartag.eartag where tag = @id", tag));
    }

    [Fact]
    public async Task Cancelled_ForANewTag_AddsAMissingEar()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1));

        var summary = await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled"), LuisSamples.Record(tag, 2, "Cancelled"));

        Assert.Equal(new LuisImportSummary(0, 1, 1, 0, 0, 0), summary);
        var stored = await LoadAsync(tag);
        Assert.Equal(EarTagStatus.Cancelled, stored.Status);
        Assert.Equal(2, stored.Pieces.Count);
        Assert.Equal("NEW,CANCELLED", await HistoryStatusesAsync(tag));
    }

    [Fact]
    public async Task Cancelled_ForAUsedTag_IsRejected()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1));
        await MarkUsedAsync(tag);

        var summary = await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled"));

        Assert.Equal(1, summary.Rejected);
        Assert.Equal(EarTagStatus.Used, (await LoadAsync(tag)).Status);
    }

    [Fact]
    public async Task Replacement_RaisesThatEarsReprintCount_WithoutChangingTheStatus()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 2));
        await MarkUsedAsync(tag);

        var summary = await ImportAsync(LuisSamples.Record(tag, 2, "Replacement", replicaCount: 1));
        var replayed = await ImportAsync(LuisSamples.Record(tag, 2, "Replacement", replicaCount: 1));

        Assert.Equal(new LuisImportSummary(0, 0, 0, 1, 0, 0), summary);
        Assert.Equal(new LuisImportSummary(0, 0, 0, 0, 1, 0), replayed);
        var stored = await LoadAsync(tag);
        Assert.Equal(EarTagStatus.Used, stored.Status);
        Assert.Equal(0, stored.Piece(1)!.ReprintCount);
        Assert.Equal(1, stored.Piece(2)!.ReprintCount);
        Assert.Equal(2, await HistoryCountAsync(tag));
    }

    [Fact]
    public async Task Replacement_ForATagThatIsNotUsed_IsRejected()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1));

        var summary = await ImportAsync(LuisSamples.Record(tag, 1, "Replacement", replicaCount: 1));

        Assert.Equal(1, summary.Rejected);
        Assert.Equal(0, (await LoadAsync(tag)).Piece(1)!.ReprintCount);
    }

    [Fact]
    public async Task RecordsThatCannotBeApplied_AreRejected_AndTheRestImported()
    {
        var good = LuisSamples.NewTag();
        var unknown = LuisSamples.NewTag();

        var summary = await ImportAsync(
            LuisSamples.Record(LuisSamples.NewTag(), 1, cph: "1/1/1"),
            LuisSamples.Record(LuisSamples.NewTag(), 1, cph: null),
            LuisSamples.Record(unknown, 1, "Replacement", replicaCount: 1),
            LuisSamples.Record(LuisSamples.NewTag(), 1, "Lost"),
            LuisSamples.Record(LuisSamples.NewTag(), 0),
            LuisSamples.Record(good, 1) with { },
            LuisSamples.Record(LuisSamples.NewTag(), 1) with { Tag = " " });

        Assert.Equal(new LuisImportSummary(1, 1, 0, 0, 0, 6), summary);
        Assert.Equal(EarTagStatus.New, (await LoadAsync(good)).Status);
    }

    [Fact]
    public async Task ARecordWithoutLookups_IsImportedWithoutThem()
    {
        var tag = LuisSamples.NewTag();
        var bare = LuisSamples.Record(tag, 1) with
        {
            Manufacturer = null,
            Specification = null,
            Country = null,
            Colour = null,
            OrderType = "Something New",
            OrderDate = null,
        };

        var summary = await ImportAsync(bare);

        Assert.Equal(new LuisImportSummary(1, 1, 0, 0, 0, 0), summary);
        var stored = await LoadAsync(tag);
        Assert.Null(stored.CountryId);
        var piece = Assert.Single(stored.Pieces);
        Assert.Null(piece.TagSpecificationId);
        Assert.Null(piece.ManufacturerId);
        Assert.Null(piece.OrderType);
    }

    [Fact]
    public async Task ASpecificationWithoutAClass_IsNotStored_AndThePieceHasNone()
    {
        var tag = LuisSamples.NewTag();
        var externalId = Random.Shared.Next(1_000_000, 9_000_000).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var record = LuisSamples.Record(tag, 1) with
        {
            Specification = new LuisTagSpecification(externalId, "No class", false, true, false, null, null, null),
        };

        await ImportAsync(record);

        Assert.Null(Assert.Single((await LoadAsync(tag)).Pieces).TagSpecificationId);
        Assert.Equal(0L, await ScalarAsync<long>("select count(*) from eartag.tag_specification where external_id = @id", externalId));
    }

    private async Task<LuisImportSummary> ImportAsync(params LuisTagRecord[] records)
    {
        await using var db = postgres.CreateRetryingDbContext();
        return await new LuisTagImporter(db, NullLogger<LuisTagImporter>.Instance)
            .ImportAsync(LuisSamples.Message(records), TestContext.Current.CancellationToken);
    }

    private async Task<EarTag> LoadAsync(string tag)
    {
        await using var db = postgres.CreateDbContext();
        return await db.Set<EarTag>().AsNoTracking().Include(t => t.Pieces)
            .SingleAsync(t => t.Tag == tag, TestContext.Current.CancellationToken);
    }

    private async Task MarkUsedAsync(string tag)
    {
        await using var db = postgres.CreateDbContext();
        var earTag = await db.Set<EarTag>().SingleAsync(t => t.Tag == tag, TestContext.Current.CancellationToken);
        earTag.MarkUsed("keeper");
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private Task<string?> CodeAsync(string table, short? id) =>
        ScalarAsync<string>($"select code from eartag.{table} where id = @id", id);

    private Task<long> HistoryCountAsync(string tag) => ScalarAsync<long>(
        "select count(*) from eartag.eartag_history h join eartag.eartag t on t.id = h.eartag_id where t.tag = @id", tag);

    private Task<string?> HistoryStatusesAsync(string tag) => ScalarAsync<string>(
        """
        select string_agg(s.code, ',' order by h.id)
        from eartag.eartag_history h
        join eartag.eartag t on t.id = h.eartag_id
        join eartag.status s on s.id = h.status
        where t.tag = @id
        """,
        tag);

    private Task<string?> LookupCountsAsync() => ScalarAsync<string>(
        """
        select concat_ws(',',
          (select count(*) from eartag.manufacturer), (select count(*) from eartag.tag_specification),
          (select count(*) from eartag.country), (select count(*) from eartag.colour))
        where @id::text is null
        """,
        null);

    private async Task<T?> ScalarAsync<T>(string sql, object? id)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id ?? DBNull.Value);
        var value = await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
        return value is null or DBNull ? default : (T)value;
    }
}
