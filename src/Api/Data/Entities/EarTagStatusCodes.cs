// <copyright file="EarTagStatusCodes.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// Converts ear tag statuses to and from the <c>code</c> column of <c>eartag.status</c> (NEW, CANCELLED, USED, DEAD).
/// </summary>
public static class EarTagStatusCodes
{
    /// <summary>Gets every status code, in lifecycle order: NEW, CANCELLED, USED, DEAD.</summary>
    public static IReadOnlyList<string> All { get; } = [.. Enum.GetValues<EarTagStatus>().Select(ToCode)];

    public static string ToCode(this EarTagStatus status) => status.ToString().ToUpperInvariant();

    public static bool TryParse(string? code, out EarTagStatus status)
    {
        status = default;
        return !string.IsNullOrWhiteSpace(code)
            && !int.TryParse(code, out _)
            && Enum.TryParse(code.Trim(), ignoreCase: true, out status)
            && Enum.IsDefined(status);
    }
}
