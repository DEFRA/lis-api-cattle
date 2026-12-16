// <copyright file="CtsWireValues.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

using System.Text.RegularExpressions;

/// <summary>
/// Converts LIS values to the form CTS holds them in. CTS keeps its own copy, so this assembly can be removed with
/// CTS without touching the API's validation.
/// </summary>
internal static partial class CtsWireValues
{
    /// <summary>
    /// Converts an ear tag to the form CTS holds it in: a current-format tag (two letters and twelve digits) without
    /// spaces; any other tag, such as the older herd-mark form, keeps its inner spaces, because CTS treats
    /// <c>UKAA2233 00012</c> and <c>UKAA223300012</c> as different tags. The ends are trimmed, runs of whitespace
    /// become one space, and letters are upper-cased.
    /// </summary>
    /// <param name="earTag">The ear tag.</param>
    /// <returns>The ear tag in CTS form, or <see langword="null"/> when there is none.</returns>
    public static string? EarTag(string? earTag)
    {
        if (string.IsNullOrWhiteSpace(earTag))
        {
            return null;
        }

        var tag = Whitespace().Replace(earTag.Trim(), " ").ToUpperInvariant();
        var compact = tag.Replace(" ", string.Empty, StringComparison.Ordinal);
        return CurrentFormatEarTag().IsMatch(compact) ? compact : tag;
    }

    /// <summary>Maps a sex (m, f, male or female, in any case) to the CTS values <c>m</c> and <c>f</c>.</summary>
    /// <param name="sex">The sex.</param>
    /// <returns>The CTS value, or <see langword="null"/> when it is not recognised.</returns>
    public static string? Sex(string? sex) => sex?.Trim().ToUpperInvariant() switch
    {
        "M" or "MALE" => "m",
        "F" or "FEMALE" => "f",
        _ => null,
    };

    [GeneratedRegex(@"\s+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^[A-Z]{2}\d{12}$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CurrentFormatEarTag();
}
