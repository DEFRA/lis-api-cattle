// <copyright file="CtsRequestKinds.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

/// <summary>
/// What a CTS request reports. Births are a <c>RegBirths</c> request; moves and deaths are both a <c>RegMovs</c>
/// request, a death being a movement with <c>MType="death"</c> at the holding where the animal died.
/// </summary>
public static class CtsRequestKinds
{
    /// <summary>Births, from a registration.</summary>
    public const string Births = "births";

    /// <summary>Moves on to or off a holding.</summary>
    public const string Moves = "moves";

    /// <summary>Deaths.</summary>
    public const string Deaths = "deaths";

    /// <summary>The CTSWeb operation that registers a request of this kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The TransferDataHex <c>type</c>.</returns>
    public static string RegisterOperation(string kind) => kind switch
    {
        Births => CtsBirthRequestBuilder.Operation,
        Moves or Deaths => CtsMovementRequestBuilder.Operation,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a CTS request kind."),
    };

    /// <summary>The CTSWeb operation that fetches the validation results of a request of this kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The TransferDataHex <c>type</c>.</returns>
    public static string ResultsOperation(string kind) => kind switch
    {
        Births => CtsGetResultsRequestBuilder.BirthResultsOperation,
        Moves or Deaths => CtsGetResultsRequestBuilder.MovementResultsOperation,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a CTS request kind."),
    };
}
