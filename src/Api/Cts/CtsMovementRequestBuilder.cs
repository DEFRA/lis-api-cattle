// <copyright file="CtsMovementRequestBuilder.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Cts;

using System.Globalization;
using System.Xml.Linq;
using Defra.Livestock.Api.Models.Requests;

/// <summary>
/// Builds the CTSWeb <c>Register_Movements_Asynchronous</c> request (register_movements_request-V1-0.xsd) for a
/// move bundle.
/// </summary>
/// <remarks>
/// The document is built without its <c>Authentication</c> element. <see cref="CtsWebClient"/> adds it when it
/// sends, so the CTS Online password is never held anywhere else.
/// </remarks>
public static class CtsMovementRequestBuilder
{
    /// <summary>The CTSWeb operation (TransferDataHex <c>type</c>) for registering movements.</summary>
    public const string Operation = "Register_Movements_Asynchronous-V1-0";

    /// <summary>The namespace of the register movements request.</summary>
    public static readonly XNamespace Namespace = "http://defra.bcms.ctws/register_movements_request";

    /// <summary>
    /// Builds the Movement request for every animal in the bundle, in a stable order, so that row <c>n</c> is always
    /// the same animal. The CTS transaction ID is the submission ID, so a resend is recognised as a duplicate.
    /// </summary>
    /// <param name="submissionId">The submission ID the API gave the bundle.</param>
    /// <param name="bundle">The move bundle.</param>
    /// <param name="requestTimeStamp">The request time stamp.</param>
    /// <returns>The request XML, without the <c>Authentication</c> element.</returns>
    public static string Build(Guid submissionId, MoveBundleRequest bundle, DateTimeOffset requestTimeStamp)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        if (bundle.Animals.Count == 0)
        {
            throw new ArgumentException("A CTS Movement request needs at least one animal.", nameof(bundle));
        }

        var location = Required(bundle.Holding?.Cph, "holding CPH");
        var movementType = Required(bundle.Direction, "direction").Trim().ToLowerInvariant();

        var moves = new XElement(Namespace + "Moves", new XAttribute("TxnId", TxnIdFor(submissionId)));
        var rowNumber = 0;

        foreach (var (earTag, animal) in OrderedAnimals(bundle))
        {
            rowNumber++;
            moves.Add(new XElement(
                Namespace + "Mov",
                new XAttribute("RowNum", rowNumber.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("Etg", earTag),
                new XAttribute("Loc", location),
                new XAttribute("MType", movementType),
                new XAttribute("MDate", animal.DateOfMove.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
        }

        var document = new XElement(
            Namespace + "RegMovs",
            new XAttribute("SchemaVersion", "1.0"),
            new XAttribute("ProgramName", CtsBirthRequestBuilder.ProgramName),
            new XAttribute("ProgramVersion", CtsBirthRequestBuilder.ProgramVersion),
            new XAttribute("RequestTimeStamp", requestTimeStamp.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
            moves);

        return document.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>
    /// The CTS transaction ID for a bundle: its submission ID (36 characters, within the 40 CTS allows).
    /// </summary>
    /// <param name="submissionId">The submission ID.</param>
    /// <returns>The transaction ID.</returns>
    public static string TxnIdFor(Guid submissionId) => submissionId.ToString("D", CultureInfo.InvariantCulture);

    /// <summary>
    /// The animals in the order their rows are numbered (by CTS ear tag, then move date), each with its ear tag in
    /// CTS form, so that CTS validation results can later be mapped back to animals by row number.
    /// </summary>
    /// <param name="bundle">The move bundle.</param>
    /// <returns>The animals in row order (row 1 first).</returns>
    public static IReadOnlyList<(string EarTag, AnimalMoveRequest Animal)> OrderedAnimals(MoveBundleRequest bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        return bundle.Animals
            .Select(a => (EarTag: Required(CtsFormat.EarTag(a.EarTag), "ear tag"), Animal: a))
            .OrderBy(a => a.EarTag, StringComparer.Ordinal)
            .ThenBy(a => a.Animal.DateOfMove)
            .ToList();
    }

    private static string Required(string? value, string field) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"The move bundle has no valid {field}, which a CTS Movement request requires.")
            : value;
}
