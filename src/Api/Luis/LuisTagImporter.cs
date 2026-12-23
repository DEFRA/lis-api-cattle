// <copyright file="LuisTagImporter.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Luis;

using System.Text.RegularExpressions;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Integrations.Luis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Imports the LUIS export's tag records into LIS's ear tags, one message in one transaction. For every record the
/// manufacturer, tag specification, country and colour are added when LIS does not have them yet. Then, by the
/// record's status:
/// <list type="bullet">
/// <item><c>New</c>: the tag number is added (new, available) if LIS does not have it, and the record's ear is added
/// to it if missing. A tag LIS already has keeps its status.</item>
/// <item><c>Cancelled</c>: the tag number is cancelled. Only a new tag can be; one already cancelled is left alone.
/// A tag LIS does not have is added already cancelled, because LUIS can send the cancellation before LIS has had the
/// tag's issue (the history is still to be loaded). Either way the record's ear is added if missing.</item>
/// <item><c>Replacement</c>: the status does not change; the ear's reprint count takes the feed's total.</item>
/// </list>
/// Importing the same records again changes nothing. A record that cannot be applied is rejected and logged, and the
/// rest are imported.
/// </summary>
public sealed partial class LuisTagImporter(DbContext dbContext, ILogger<LuisTagImporter> logger) : ILuisTagImporter
{
    /// <summary>Who the feed's changes are recorded as made by.</summary>
    public const string ChangedBy = "LUIS";

    /// <summary>The reason recorded when the feed cancels a tag.</summary>
    public const string CancelReason = "Cancelled in LUIS";

    /// <summary>
    /// Initializes a new instance of the <see cref="LuisTagImporter"/> class with the read-write context.
    /// </summary>
    /// <param name="dbContext">The read-write Postgres context.</param>
    /// <param name="logger">The logger.</param>
    public LuisTagImporter(CattleDbContext dbContext, ILogger<LuisTagImporter> logger)
        : this((DbContext)dbContext, logger)
    {
    }

    /// <inheritdoc />
    public async Task<LuisImportSummary> ImportAsync(ImportLuisTags message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var strategy = dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(ct => ImportOnceAsync(message, ct), cancellationToken);
    }

    [GeneratedRegex(@"^\d{2}/\d{3}/\d{4}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CphFormat();

    private static EarTagOrderType? OrderTypeOf(string? value) =>
        value is not null
        && Enum.TryParse<EarTagOrderType>(value.Replace(" ", string.Empty, StringComparison.Ordinal), ignoreCase: true, out var type)
        && Enum.IsDefined(type)
            ? type
            : null;

    /// <summary>Adds the record's ear to the tag number when it has no piece for that ear.</summary>
    /// <returns>Whether the piece was added.</returns>
    private static bool AddPieceIfMissing(EarTag earTag, LuisTagRecord record, Lookups lookups, Counts counts)
    {
        var forTag = (short)record.ForTag;
        if (earTag.Piece(forTag) is not null)
        {
            return false;
        }

        earTag.AddPiece(new EarTagPiece(
            forTag,
            lookups.Specification(record.Specification),
            lookups.Manufacturer(record.Manufacturer),
            OrderTypeOf(record.OrderType),
            record.OrderDate,
            record.DefraRef));
        counts.PiecesAdded++;
        return true;
    }

    private async Task<LuisImportSummary> ImportOnceAsync(ImportLuisTags message, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var lookups = await AddLookupsAsync(message.Tags, cancellationToken);

        var numbers = message.Tags
            .Where(r => !string.IsNullOrWhiteSpace(r.Tag))
            .Select(r => EarTag.Normalise(r.Tag!))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var tags = await dbContext.Set<EarTag>()
            .Include(t => t.Pieces)
            .Where(t => numbers.Contains(t.Tag))
            .ToDictionaryAsync(t => t.Tag, StringComparer.Ordinal, cancellationToken);

        var counts = new Counts();
        foreach (var record in message.Tags)
        {
            Apply(record, tags, lookups, counts);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new LuisImportSummary(counts.TagsAdded, counts.PiecesAdded, counts.Cancelled, counts.Replicas, counts.Unchanged, counts.Rejected);
    }

    private void Apply(LuisTagRecord record, Dictionary<string, EarTag> tags, Lookups lookups, Counts counts)
    {
        if (string.IsNullOrWhiteSpace(record.Tag))
        {
            Reject(record, "it has no tag number", counts);
            return;
        }

        if (record.ForTag is < 1 or > short.MaxValue)
        {
            Reject(record, "its ear (For_Tag) is not 1 or more", counts);
            return;
        }

        var number = EarTag.Normalise(record.Tag);
        switch (record.Status?.Trim().ToLowerInvariant())
        {
            case "new":
                ApplyNew(record, number, tags, lookups, counts);
                break;
            case "cancelled":
                ApplyCancelled(record, number, tags, lookups, counts);
                break;
            case "replacement":
                ApplyReplacement(record, number, tags, counts);
                break;
            default:
                Reject(record, "its status is not New, Cancelled or Replacement", counts);
                break;
        }
    }

    private void ApplyNew(LuisTagRecord record, string number, Dictionary<string, EarTag> tags, Lookups lookups, Counts counts)
    {
        if (!tags.TryGetValue(number, out var earTag))
        {
            earTag = Issue(record, number, tags, lookups, counts);
            if (earTag is null)
            {
                return;
            }

            AddPieceIfMissing(earTag, record, lookups, counts);
            return;
        }

        if (!AddPieceIfMissing(earTag, record, lookups, counts))
        {
            counts.Unchanged++;
        }
    }

    private void ApplyCancelled(LuisTagRecord record, string number, Dictionary<string, EarTag> tags, Lookups lookups, Counts counts)
    {
        if (!tags.TryGetValue(number, out var earTag))
        {
            // LUIS cancelled a tag LIS has not had issued yet: it is added and cancelled before it is saved, so it is
            // stored cancelled with one history row. The New record, when it comes, leaves it cancelled.
            earTag = Issue(record, number, tags, lookups, counts);
            if (earTag is null)
            {
                return;
            }

            AddPieceIfMissing(earTag, record, lookups, counts);
            earTag.Cancel(CancelReason, ChangedBy);
            counts.Cancelled++;
            return;
        }

        if (earTag.Status == EarTagStatus.Cancelled)
        {
            // Both ears of a number come cancelled, and a page can be delivered again.
            if (!AddPieceIfMissing(earTag, record, lookups, counts))
            {
                counts.Unchanged++;
            }

            return;
        }

        try
        {
            earTag.Cancel(CancelReason, ChangedBy);
            counts.Cancelled++;
            AddPieceIfMissing(earTag, record, lookups, counts);
        }
        catch (EarTagTransitionException ex)
        {
            Reject(record, ex.Message, counts);
        }
    }

    /// <summary>Adds a tag number LIS does not have, or rejects the record when its CPH is not valid.</summary>
    private EarTag? Issue(LuisTagRecord record, string number, Dictionary<string, EarTag> tags, Lookups lookups, Counts counts)
    {
        if (record.Cph is null || !CphFormat().IsMatch(record.Cph))
        {
            Reject(record, "its CPH is missing or not in the form 12/345/6789", counts);
            return null;
        }

        var earTag = EarTag.Issue(number, record.Cph, record.Herd, lookups.Country(record.Country), lookups.Colour(record.Colour), ChangedBy);
        dbContext.Add(earTag);
        tags[number] = earTag;
        counts.TagsAdded++;
        return earTag;
    }

    private void ApplyReplacement(LuisTagRecord record, string number, Dictionary<string, EarTag> tags, Counts counts)
    {
        if (!tags.TryGetValue(number, out var earTag))
        {
            Reject(record, "LIS does not have the tag", counts);
            return;
        }

        var piece = earTag.Piece((short)record.ForTag);
        if (piece is null)
        {
            Reject(record, $"LIS does not have the tag's piece for ear {record.ForTag}", counts);
            return;
        }

        if (record.ReplicaCount < 0)
        {
            Reject(record, "its replica count is negative", counts);
            return;
        }

        try
        {
            var before = piece.ReprintCount;
            earTag.RecordReplica(piece.ForTag, record.ReplicaCount);

            if (piece.ReprintCount > before)
            {
                counts.Replicas++;
            }
            else
            {
                counts.Unchanged++;
            }
        }
        catch (EarTagTransitionException ex)
        {
            Reject(record, ex.Message, counts);
        }
    }

    private void Reject(LuisTagRecord record, string reason, Counts counts)
    {
        counts.Rejected++;
        LogRecordRejected(record.Tag, record.ForTag, record.Status, reason);
    }

    private async Task<Lookups> AddLookupsAsync(IReadOnlyList<LuisTagRecord> records, CancellationToken cancellationToken)
    {
        var lookups = new Lookups();

        foreach (var manufacturer in records.Select(r => r.Manufacturer).OfType<LuisTagManufacturer>().DistinctBy(m => m.ExternalId))
        {
            lookups.Manufacturers[manufacturer.ExternalId] = await AddManufacturerAsync(manufacturer, cancellationToken);
        }

        var specifications = records
            .Where(r => r.Specification is not null)
            .DistinctBy(r => r.Specification!.ExternalId);
        foreach (var record in specifications)
        {
            var specification = record.Specification!;
            if (string.IsNullOrWhiteSpace(specification.TagClass))
            {
                // tag_class is required; the piece is stored without its specification.
                LogSpecificationWithoutClass(specification.ExternalId);
                continue;
            }

            lookups.Specifications[specification.ExternalId] =
                await AddSpecificationAsync(specification, lookups.Manufacturer(record.Manufacturer), cancellationToken);
        }

        foreach (var code in records.Select(r => r.Country).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            lookups.Countries[code] = await AddCodeAsync("country", code, cancellationToken);
        }

        foreach (var code in records.Select(r => r.Colour).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            lookups.Colours[code] = await AddCodeAsync("colour", code, cancellationToken);
        }

        return lookups;
    }

    // Each lookup is added if missing and its id read in one statement. The second select does not see the row the
    // first one inserts, so exactly one row comes back. ToListAsync, because EF must not wrap a data-modifying CTE.
    private async Task<long> AddManufacturerAsync(LuisTagManufacturer manufacturer, CancellationToken cancellationToken)
    {
        var name = manufacturer.Name ?? manufacturer.ExternalId;
        var ids = await dbContext.Database.SqlQuery<long>($"""
            with inserted as (
              insert into eartag.manufacturer (external_id, name)
              values ({manufacturer.ExternalId}, {name})
              on conflict (external_id) do nothing
              returning id)
            select id as "Value" from inserted
            union all
            select id from eartag.manufacturer where external_id = {manufacturer.ExternalId}
            """).ToListAsync(cancellationToken);
        return ids[0];
    }

    private async Task<long> AddSpecificationAsync(LuisTagSpecification specification, long? manufacturerId, CancellationToken cancellationToken)
    {
        var ids = await dbContext.Database.SqlQuery<long>($"""
            with inserted as (
              insert into eartag.tag_specification
                (external_id, name, manufacturer_id, is_eid, is_primary, is_slaughter, legacy_code, manufacturer_code, tag_class)
              values ({specification.ExternalId}, {specification.Name}, {manufacturerId}, {specification.IsEid},
                      {specification.IsPrimary}, {specification.IsSlaughter}, {specification.LegacyCode},
                      {specification.ManufacturerCode}, {specification.TagClass})
              on conflict (external_id) do nothing
              returning id)
            select id as "Value" from inserted
            union all
            select id from eartag.tag_specification where external_id = {specification.ExternalId}
            """).ToListAsync(cancellationToken);
        return ids[0];
    }

    private async Task<short> AddCodeAsync(string table, string code, CancellationToken cancellationToken)
    {
        // The table is one of two constants, never input; the code is a parameter.
        FormattableString sql = table switch
        {
            "country" => $"""
                with inserted as (insert into eartag.country (code) values ({code}) on conflict (code) do nothing returning id)
                select id as "Value" from inserted
                union all
                select id from eartag.country where code = {code}
                """,
            "colour" => $"""
                with inserted as (insert into eartag.colour (code) values ({code}) on conflict (code) do nothing returning id)
                select id as "Value" from inserted
                union all
                select id from eartag.colour where code = {code}
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(table), table, "Not a code lookup."),
        };

        var ids = await dbContext.Database.SqlQuery<short>(sql).ToListAsync(cancellationToken);
        return ids[0];
    }

    [LoggerMessage(LogLevel.Warning, "LUIS record for tag {Tag} ear {ForTag} ({Status}) rejected: {Reason}")]
    private partial void LogRecordRejected(string? tag, int forTag, string? status, string reason);

    [LoggerMessage(LogLevel.Warning, "LUIS approved tag {ExternalId} has no tag class, so it is not stored; its pieces have no specification")]
    private partial void LogSpecificationWithoutClass(string externalId);

    private sealed class Counts
    {
        public int TagsAdded { get; set; }

        public int PiecesAdded { get; set; }

        public int Cancelled { get; set; }

        public int Replicas { get; set; }

        public int Unchanged { get; set; }

        public int Rejected { get; set; }
    }

    private sealed class Lookups
    {
        public Dictionary<string, long> Manufacturers { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, long> Specifications { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, short> Countries { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, short> Colours { get; } = new(StringComparer.Ordinal);

        public long? Manufacturer(LuisTagManufacturer? manufacturer) =>
            manufacturer is not null && Manufacturers.TryGetValue(manufacturer.ExternalId, out var id) ? id : null;

        public long? Specification(LuisTagSpecification? specification) =>
            specification is not null && Specifications.TryGetValue(specification.ExternalId, out var id) ? id : null;

        public short? Country(string? code) => code is not null && Countries.TryGetValue(code, out var id) ? id : null;

        public short? Colour(string? code) => code is not null && Colours.TryGetValue(code, out var id) ? id : null;
    }
}
