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

        summary.ShouldBe(new LuisImportSummary(1, 2, 0, 0, 0, 0));
        var stored = await LoadAsync(tag);
        stored.Status.ShouldBe(EarTagStatus.New);
        stored.Cph.ShouldBe("01/001/0003");
        stored.Herd.ShouldBe("240001");
        stored.StatusChangedBy.ShouldBe("LUIS");
        (await CodeAsync("country", stored.CountryId)).ShouldBe("UK");
        (await CodeAsync("colour", stored.ColourId)).ShouldBe("Yellow");
        stored.Pieces.Select(p => p.ForTag).Order().ShouldBe([(short)1, (short)2]);
        stored.Pieces.ShouldAllBe(p => p.OrderType == EarTagOrderType.Conventional);
        stored.Pieces.ShouldAllBe(p => p.OrderDate == new DateTimeOffset(2026, 8, 28, 14, 3, 2, TimeSpan.Zero));
        (await ScalarAsync<string>("select external_id from eartag.tag_specification where id = @id", stored.Piece(1)!.TagSpecificationId)).ShouldBe("1085");
        (await ScalarAsync<string>("select external_id from eartag.tag_specification where id = @id", stored.Piece(2)!.TagSpecificationId)).ShouldBe("1086");
        (await ScalarAsync<string>("select external_id from eartag.manufacturer where id = @id", stored.Piece(1)!.ManufacturerId)).ShouldBe("33");
        const string specification = "select s.name || '|' || s.tag_class || '|' || m.external_id from eartag.tag_specification s "
            + "join eartag.manufacturer m on m.id = s.manufacturer_id where s.id = @id";
        (await ScalarAsync<string>(specification, stored.Piece(1)!.TagSpecificationId)).ShouldBe("Ultra Junior Visual|Flag|33");
    }

    [Fact]
    public async Task ImportingTheSameRecordsAgain_ChangesNothing()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 2));
        var lookups = await LookupCountsAsync();

        var summary = await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 2));

        summary.ShouldBe(new LuisImportSummary(0, 0, 0, 0, 2, 0));
        (await LoadAsync(tag)).Pieces.Count.ShouldBe(2);
        (await LookupCountsAsync()).ShouldBe(lookups);
        (await HistoryCountAsync(tag)).ShouldBe(1);
    }

    [Fact]
    public async Task New_ForATagLisHasCancelled_LeavesItsStatusAndAddsAMissingEar()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1));
        await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled"));

        var summary = await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 2));

        summary.ShouldBe(new LuisImportSummary(0, 1, 0, 0, 1, 0));
        var stored = await LoadAsync(tag);
        stored.Status.ShouldBe(EarTagStatus.Cancelled);
        stored.Pieces.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Cancelled_CancelsTheTagNumberOnce_ForBothEars()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 2));

        var summary = await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled"), LuisSamples.Record(tag, 2, "CANCELLED"));

        summary.ShouldBe(new LuisImportSummary(0, 0, 1, 0, 1, 0));
        var stored = await LoadAsync(tag);
        stored.Status.ShouldBe(EarTagStatus.Cancelled);
        stored.StatusReason.ShouldBe(LuisTagImporter.CancelReason);
        stored.StatusChangedBy.ShouldBe(LuisTagImporter.ChangedBy);
        (await HistoryCountAsync(tag)).ShouldBe(2);
    }

    [Fact]
    public async Task NewThenCancelledInOneMessage_AddsTheTagAndCancelsIt()
    {
        var tag = LuisSamples.NewTag();

        var summary = await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 1, "Cancelled"));

        summary.ShouldBe(new LuisImportSummary(1, 1, 1, 0, 0, 0));
        (await LoadAsync(tag)).Status.ShouldBe(EarTagStatus.Cancelled);
    }

    [Fact]
    public async Task Cancelled_ForATagLisDoesNotHave_AddsItCancelledWithItsEars()
    {
        var tag = LuisSamples.NewTag();

        var summary = await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled"), LuisSamples.Record(tag, 2, "Cancelled"));

        summary.ShouldBe(new LuisImportSummary(1, 2, 1, 0, 0, 0));
        var stored = await LoadAsync(tag);
        stored.Status.ShouldBe(EarTagStatus.Cancelled);
        stored.StatusReason.ShouldBe(LuisTagImporter.CancelReason);
        stored.StatusChangedBy.ShouldBe(LuisTagImporter.ChangedBy);
        stored.Pieces.Select(p => (int)p.ForTag).Order().ShouldBe([1, 2]);
        (await HistoryStatusesAsync(tag)).ShouldBe("CANCELLED");
    }

    [Fact]
    public async Task Cancelled_ForATagLisDoesNotHave_ThenItsNewRecords_LeavesItCancelled()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled"), LuisSamples.Record(tag, 2, "Cancelled"));

        var again = await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled"), LuisSamples.Record(tag, 2, "Cancelled"));
        var history = await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 2));

        again.ShouldBe(new LuisImportSummary(0, 0, 0, 0, 2, 0));
        history.ShouldBe(new LuisImportSummary(0, 0, 0, 0, 2, 0));
        (await LoadAsync(tag)).Status.ShouldBe(EarTagStatus.Cancelled);
        (await HistoryStatusesAsync(tag)).ShouldBe("CANCELLED");
    }

    [Fact]
    public async Task Cancelled_ForATagLisDoesNotHave_WithoutAValidCph_IsRejected()
    {
        var tag = LuisSamples.NewTag();

        var summary = await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled", cph: "1/1/1"));

        summary.ShouldBe(new LuisImportSummary(0, 0, 0, 0, 0, 1));
        (await ScalarAsync<long>("select count(*) from eartag.eartag where tag = @id", tag)).ShouldBe(0);
    }

    [Fact]
    public async Task Cancelled_ForANewTag_AddsAMissingEar()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1));

        var summary = await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled"), LuisSamples.Record(tag, 2, "Cancelled"));

        summary.ShouldBe(new LuisImportSummary(0, 1, 1, 0, 0, 0));
        var stored = await LoadAsync(tag);
        stored.Status.ShouldBe(EarTagStatus.Cancelled);
        stored.Pieces.Count.ShouldBe(2);
        (await HistoryStatusesAsync(tag)).ShouldBe("NEW,CANCELLED");
    }

    [Fact]
    public async Task Cancelled_ForAUsedTag_IsRejected()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1));
        await MarkUsedAsync(tag);

        var summary = await ImportAsync(LuisSamples.Record(tag, 1, "Cancelled"));

        summary.Rejected.ShouldBe(1);
        (await LoadAsync(tag)).Status.ShouldBe(EarTagStatus.Used);
    }

    [Fact]
    public async Task Replacement_RaisesThatEarsReprintCount_WithoutChangingTheStatus()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1), LuisSamples.Record(tag, 2));
        await MarkUsedAsync(tag);

        var summary = await ImportAsync(LuisSamples.Record(tag, 2, "Replacement", replicaCount: 1));
        var replayed = await ImportAsync(LuisSamples.Record(tag, 2, "Replacement", replicaCount: 1));

        summary.ShouldBe(new LuisImportSummary(0, 0, 0, 1, 0, 0));
        replayed.ShouldBe(new LuisImportSummary(0, 0, 0, 0, 1, 0));
        var stored = await LoadAsync(tag);
        stored.Status.ShouldBe(EarTagStatus.Used);
        stored.Piece(1)!.ReprintCount.ShouldBe(0);
        stored.Piece(2)!.ReprintCount.ShouldBe(1);
        (await HistoryCountAsync(tag)).ShouldBe(2);
    }

    [Fact]
    public async Task Replacement_ForATagThatIsNotUsed_IsRejected()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1));

        var summary = await ImportAsync(LuisSamples.Record(tag, 1, "Replacement", replicaCount: 1));

        summary.Rejected.ShouldBe(1);
        (await LoadAsync(tag)).Piece(1)!.ReprintCount.ShouldBe(0);
    }

    [Fact]
    public async Task Replacement_ForAnEarLisDoesNotHave_IsRejected()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1));
        await MarkUsedAsync(tag);

        var summary = await ImportAsync(LuisSamples.Record(tag, 2, "Replacement", replicaCount: 1));

        summary.ShouldBe(new LuisImportSummary(0, 0, 0, 0, 0, 1));
        (await LoadAsync(tag)).Pieces.ShouldHaveSingleItem().ForTag.ShouldBe((short)1);
    }

    [Fact]
    public async Task Replacement_WithANegativeCount_IsRejected()
    {
        var tag = LuisSamples.NewTag();
        await ImportAsync(LuisSamples.Record(tag, 1));
        await MarkUsedAsync(tag);

        var summary = await ImportAsync(LuisSamples.Record(tag, 1, "Replacement", replicaCount: -1));

        summary.ShouldBe(new LuisImportSummary(0, 0, 0, 0, 0, 1));
        (await LoadAsync(tag)).Piece(1)!.ReprintCount.ShouldBe(0);
    }

    [Fact]
    public async Task ARecordWithoutAStatus_IsRejected()
    {
        var tag = LuisSamples.NewTag();

        var summary = await ImportAsync(LuisSamples.Record(tag, 1) with { Status = null });

        summary.ShouldBe(new LuisImportSummary(0, 0, 0, 0, 0, 1));
        (await ScalarAsync<long>("select count(*) from eartag.eartag where tag = @id", tag)).ShouldBe(0);
    }

    [Fact]
    public async Task AManufacturerWithoutAName_IsStoredUnderItsId()
    {
        var externalId = $"9{Random.Shared.Next(100_000, 999_999)}";

        await ImportAsync(LuisSamples.Record(LuisSamples.NewTag(), 1) with { Manufacturer = new LuisTagManufacturer(externalId, null) });

        (await ScalarAsync<string>("select name from eartag.manufacturer where external_id = @id", externalId)).ShouldBe(externalId);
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

        summary.ShouldBe(new LuisImportSummary(1, 1, 0, 0, 0, 6));
        (await LoadAsync(good)).Status.ShouldBe(EarTagStatus.New);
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

        summary.ShouldBe(new LuisImportSummary(1, 1, 0, 0, 0, 0));
        var stored = await LoadAsync(tag);
        stored.CountryId.ShouldBeNull();
        var piece = stored.Pieces.ShouldHaveSingleItem();
        piece.TagSpecificationId.ShouldBeNull();
        piece.ManufacturerId.ShouldBeNull();
        piece.OrderType.ShouldBeNull();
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

        (await LoadAsync(tag)).Pieces.ShouldHaveSingleItem().TagSpecificationId.ShouldBeNull();
        (await ScalarAsync<long>("select count(*) from eartag.tag_specification where external_id = @id", externalId)).ShouldBe(0L);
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
