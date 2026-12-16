// <copyright file="CtsBirthRequestBuilder.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

using System.Globalization;
using System.Xml.Linq;
using Defra.Livestock.Messaging.Contracts;

/// <summary>
/// Builds the CTSWeb <c>RegBirths</c> request (<c>register_births_request-V1-0.xsd</c>) for the births LIS recorded
/// for one registration.
/// </summary>
public static class CtsBirthRequestBuilder
{
    /// <summary>The CTSWeb operation (TransferDataHex <c>type</c>) for registering births.</summary>
    public const string Operation = "Register_Births_Asynchronous-V1-0";

    /// <summary>The namespace of the register births request.</summary>
    public static readonly XNamespace Namespace = "http://defra.bcms.ctws/register_births_request";

    /// <summary>
    /// Builds the request, one <c>Birth</c> row per animal in ear tag order, so that row <c>n</c> is always the same
    /// animal. The CTS transaction ID is the submission ID, so a resend is recognised as a duplicate. The birth and
    /// postal location is the holding the births were registered at.
    /// </summary>
    /// <param name="births">The births LIS recorded.</param>
    /// <param name="requestTimeStamp">The request time stamp.</param>
    /// <returns>The request XML, without the <c>Authentication</c> element.</returns>
    public static string Build(BirthsRecorded births, DateTimeOffset requestTimeStamp)
    {
        ArgumentNullException.ThrowIfNull(births);

        if (births.Births.Count == 0)
        {
            throw new ArgumentException("A CTS Birth request needs at least one animal.", nameof(births));
        }

        var location = Required(births.Cph, "holding CPH", "the registration");
        var rows = new XElement(Namespace + "Births", new XAttribute("TxnId", TxnIdFor(births.SubmissionId)));
        var rowNumber = 0;

        foreach (var (earTag, birth) in OrderedRows(births))
        {
            rowNumber++;
            var row = new XElement(
                Namespace + "Birth",
                new XAttribute("RowNum", rowNumber.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("Etg", earTag),
                new XAttribute("Dob", (birth.DateOfBirth ?? throw Missing("date of birth", earTag)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                new XAttribute("Brd", Required(birth.Breed, "breed", earTag)),
                new XAttribute("Sex", Required(CtsWireValues.Sex(birth.Sex), "sex", earTag)),
                new XAttribute("GdEtg", Required(CtsWireValues.EarTag(birth.GeneticDamEarTag), "genetic dam ear tag", earTag)));

            AddOptional(row, "SuEtg", CtsWireValues.EarTag(birth.SurrogateDamEarTag));
            AddOptional(row, "SiEtg", CtsWireValues.EarTag(birth.SireEarTag));
            row.Add(new XAttribute("BLoc", location), new XAttribute("PLoc", location));
            rows.Add(row);
        }

        var document = new XElement(
            Namespace + "RegBirths",
            new XAttribute("SchemaVersion", "1.0"),
            new XAttribute("ProgramName", CtsProgram.Name),
            new XAttribute("ProgramVersion", CtsProgram.Version),
            new XAttribute("RequestTimeStamp", requestTimeStamp.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
            rows);

        return document.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>The CTS transaction ID: the submission ID (36 characters, within the 40 CTS allows).</summary>
    /// <param name="submissionId">The submission ID.</param>
    /// <returns>The transaction ID.</returns>
    public static string TxnIdFor(Guid submissionId) => submissionId.ToString("D", CultureInfo.InvariantCulture);

    /// <summary>The births in row order (row 1 first), each with its ear tag in CTS form.</summary>
    /// <param name="births">The births.</param>
    /// <returns>The rows.</returns>
    public static IReadOnlyList<(string EarTag, RecordedBirth Birth)> OrderedRows(BirthsRecorded births)
    {
        ArgumentNullException.ThrowIfNull(births);
        return births.Births
            .Select(b => (EarTag: Required(CtsWireValues.EarTag(b.EarTag), "ear tag", "a birth"), Birth: b))
            .OrderBy(b => b.EarTag, StringComparer.Ordinal)
            .ToList();
    }

    private static void AddOptional(XElement row, string name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            row.Add(new XAttribute(name, value));
        }
    }

    private static string Required(string? value, string field, string animal) =>
        string.IsNullOrWhiteSpace(value) ? throw Missing(field, animal) : value;

    private static InvalidOperationException Missing(string field, string animal) =>
        new($"{animal} has no valid {field}, which a CTS Birth request requires.");
}
