// <copyright file="CtsMovementRequestBuilder.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

using System.Globalization;
using System.Xml.Linq;
using Defra.Livestock.Messaging.Contracts;

/// <summary>
/// Builds the CTSWeb <c>RegMovs</c> request (<c>register_movements_request-V1-0.xsd</c>) for the moves, or the
/// deaths, LIS recorded for one move bundle. A death is a movement with <c>MType="death"</c> at the holding where
/// the animal died.
/// </summary>
public static class CtsMovementRequestBuilder
{
    /// <summary>The CTSWeb operation (TransferDataHex <c>type</c>) for registering movements.</summary>
    public const string Operation = "Register_Movements_Asynchronous-V1-0";

    /// <summary>The <c>MType</c> of a death.</summary>
    public const string Death = "death";

    /// <summary>The namespace of the register movements request.</summary>
    public static readonly XNamespace Namespace = "http://defra.bcms.ctws/register_movements_request";

    /// <summary>Builds the request for moves on to or off a holding.</summary>
    /// <param name="moves">The moves LIS recorded.</param>
    /// <param name="requestTimeStamp">The request time stamp.</param>
    /// <returns>The request XML, without the <c>Authentication</c> element.</returns>
    public static string Build(MovesRecorded moves, DateTimeOffset requestTimeStamp)
    {
        ArgumentNullException.ThrowIfNull(moves);
        var movementType = Required(moves.Direction, "direction").Trim().ToLowerInvariant();
        return Build(moves.SubmissionId, moves.Cph, movementType, OrderedRows(moves), requestTimeStamp);
    }

    /// <summary>Builds the request for deaths.</summary>
    /// <param name="deaths">The deaths LIS recorded.</param>
    /// <param name="requestTimeStamp">The request time stamp.</param>
    /// <returns>The request XML, without the <c>Authentication</c> element.</returns>
    public static string Build(DeathsRecorded deaths, DateTimeOffset requestTimeStamp)
    {
        ArgumentNullException.ThrowIfNull(deaths);
        return Build(deaths.SubmissionId, deaths.Cph, Death, OrderedRows(deaths), requestTimeStamp);
    }

    /// <summary>The moves in row order (by CTS ear tag, then date), each with its ear tag in CTS form.</summary>
    /// <param name="moves">The moves.</param>
    /// <returns>The rows.</returns>
    public static IReadOnlyList<(string EarTag, DateOnly Date)> OrderedRows(MovesRecorded moves)
    {
        ArgumentNullException.ThrowIfNull(moves);
        return Order(moves.Moves.Select(m => (m.EarTag, m.DateOfMove)));
    }

    /// <summary>The deaths in row order (by CTS ear tag, then date), each with its ear tag in CTS form.</summary>
    /// <param name="deaths">The deaths.</param>
    /// <returns>The rows.</returns>
    public static IReadOnlyList<(string EarTag, DateOnly Date)> OrderedRows(DeathsRecorded deaths)
    {
        ArgumentNullException.ThrowIfNull(deaths);
        return Order(deaths.Deaths.Select(d => (d.EarTag, d.DateOfDeath)));
    }

    private static List<(string EarTag, DateOnly Date)> Order(IEnumerable<(string EarTag, DateOnly Date)> rows) =>
        rows.Select(r => (EarTag: Required(CtsWireValues.EarTag(r.EarTag), "ear tag"), r.Date))
            .OrderBy(r => r.EarTag, StringComparer.Ordinal)
            .ThenBy(r => r.Date)
            .ToList();

    private static string Build(
        Guid submissionId,
        string cph,
        string movementType,
        IReadOnlyList<(string EarTag, DateOnly Date)> rows,
        DateTimeOffset requestTimeStamp)
    {
        if (rows.Count == 0)
        {
            throw new ArgumentException("A CTS Movement request needs at least one animal.", nameof(rows));
        }

        var location = Required(cph, "holding CPH");
        var moves = new XElement(Namespace + "Moves", new XAttribute("TxnId", CtsBirthRequestBuilder.TxnIdFor(submissionId)));
        var rowNumber = 0;

        foreach (var (earTag, date) in rows)
        {
            rowNumber++;
            moves.Add(new XElement(
                Namespace + "Mov",
                new XAttribute("RowNum", rowNumber.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("Etg", earTag),
                new XAttribute("Loc", location),
                new XAttribute("MType", movementType),
                new XAttribute("MDate", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
        }

        var document = new XElement(
            Namespace + "RegMovs",
            new XAttribute("SchemaVersion", "1.0"),
            new XAttribute("ProgramName", CtsProgram.Name),
            new XAttribute("ProgramVersion", CtsProgram.Version),
            new XAttribute("RequestTimeStamp", requestTimeStamp.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
            moves);

        return document.ToString(SaveOptions.DisableFormatting);
    }

    private static string Required(string? value, string field) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"The moves have no valid {field}, which a CTS Movement request requires.")
            : value;
}
