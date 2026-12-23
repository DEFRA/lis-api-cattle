// <copyright file="LuisExportMapper.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

using System.Globalization;
using Defra.Livestock.Integrations.Luis.Export;

/// <summary>
/// Turns a downloaded export page into the messages that carry it to the importer.
/// </summary>
public static class LuisExportMapper
{
    private static readonly TimeZoneInfo UkTime = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    /// <summary>
    /// Splits a page into messages of at most <paramref name="maxTagsPerMessage"/> records each, in order.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="maxTagsPerMessage">The most records in one message; values below 1 mean 1.</param>
    /// <returns>The messages; none for an empty page.</returns>
    public static IReadOnlyList<ImportLuisTags> ToMessages(LuisExportResponse page, int maxTagsPerMessage)
    {
        ArgumentNullException.ThrowIfNull(page);

        var records = page.Tags ?? [];
        if (records.Count == 0)
        {
            return [];
        }

        var exportIds = ExportIdsOf(page);
        var chunks = records.Select(ToRecord).Chunk(Math.Max(1, maxTagsPerMessage)).ToList();

        return chunks
            .Select((chunk, index) => new ImportLuisTags
            {
                ExportIds = exportIds,
                Part = index + 1,
                Parts = chunks.Count,
                Tags = chunk,
            })
            .ToList();
    }

    /// <summary>Gets the distinct export IDs of a page's records, in order.</summary>
    /// <param name="page">The page.</param>
    /// <returns>The export IDs.</returns>
    public static IReadOnlyList<int> ExportIdsOf(LuisExportResponse page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return (page.Tags ?? []).Select(t => t.ExportId).Distinct().ToList();
    }

    /// <summary>Maps one export record, leaving out what LIS does not keep.</summary>
    /// <param name="record">The record.</param>
    /// <returns>The record for the importer.</returns>
    public static LuisTagRecord ToRecord(LuisExportRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new LuisTagRecord
        {
            Tag = Clean(record.Tag?.PrintedTag),
            ForTag = record.ForTag,
            Status = Clean(record.Status),
            Cph = Clean(record.Cph),
            Herd = Clean(record.Herd),
            Country = Clean(record.Country),
            Colour = Clean(record.Colour),
            OrderType = Clean(record.OrderType),
            OrderDate = ParseUkTime(record.OrderDate),
            DefraRef = Clean(record.DefraRef),
            ReplicaCount = record.TagReplicaCount,
            Manufacturer = record.Manufacturer is { } m
                ? new LuisTagManufacturer(m.ManufacturerId.ToString(CultureInfo.InvariantCulture), Clean(m.ManufacturerName))
                : null,
            Specification = record.ApprovedTag is { } a
                ? new LuisTagSpecification(
                    a.ApprovedTagId.ToString(CultureInfo.InvariantCulture),
                    Clean(a.TagName),
                    a.TagEid,
                    a.TagPrimary,
                    a.TagSlaughter,
                    Clean(a.LegacyCode),
                    Clean(a.ManufacturersCode),
                    Clean(a.TagClassName))
                : null,
        };
    }

    /// <summary>
    /// Reads a LUIS time. LUIS sends UK local time without an offset, so the UK offset in force at that time is added;
    /// a time that carries an offset keeps it.
    /// </summary>
    /// <param name="value">The time as LUIS sent it.</param>
    /// <returns>The time, or <see langword="null"/> when it is missing or cannot be read.</returns>
    public static DateTimeOffset? ParseUkTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
        {
            return null;
        }

        return parsed.Kind switch
        {
            DateTimeKind.Utc => new DateTimeOffset(parsed),
            DateTimeKind.Local => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture),
            _ => new DateTimeOffset(parsed, UkTime.GetUtcOffset(parsed)),
        };
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
