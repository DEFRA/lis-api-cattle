// <copyright file="MoveRuleCodes.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Validation;

/// <summary>
/// The reasons LIS turns down one animal in a move bundle (LREG-1061). They are checked when the bundle is processed,
/// under a lock on the animals, because they depend on where each animal is at that moment.
/// </summary>
/// <remarks>
/// These are LIS codes, not CTWS codes: LIS is the primary record, so the rules are its own. A rejected animal is not
/// sent to CTS.
/// </remarks>
public static class MoveRuleCodes
{
    /// <summary>LIS has no animal with the ear tag.</summary>
    public const string AnimalNotFound = "LISMOV001";

    /// <summary>The animal is dead, so cannot move.</summary>
    public const string AnimalDead = "LISMOV002";

    /// <summary>An off move from a holding the animal is not on.</summary>
    public const string NotOnHolding = "LISMOV003";

    /// <summary>An on move to the holding the animal is already on.</summary>
    public const string AlreadyOnHolding = "LISMOV004";

    private static readonly Dictionary<string, string> Descriptions = new(StringComparer.OrdinalIgnoreCase)
    {
        [AnimalNotFound] = "Animal not found",
        [AnimalDead] = "Animal is dead",
        [NotOnHolding] = "Animal is not on the holding",
        [AlreadyOnHolding] = "Animal is already on the holding",
    };

    /// <summary>Gets the text for a move rule code.</summary>
    /// <param name="code">The code.</param>
    /// <returns>The text, or the code itself when it is not a move rule code.</returns>
    public static string GetDescription(string code) => Descriptions.TryGetValue(code, out var text) ? text : code;
}
