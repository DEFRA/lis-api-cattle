// <copyright file="CorrelationIdContext.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging.Correlation;

/// <summary>
/// Holds the correlation ID for the current execution flow so it follows async calls (Correlation ID standard).
/// </summary>
public static class CorrelationIdContext
{
    /// <summary>The header that carries the correlation ID on every call to an upstream service.</summary>
    public const string HeaderName = "x-cdp-request-id";

    private static readonly AsyncLocal<string?> CorrelationId = new();

    /// <summary>Gets or sets the correlation ID for the current execution flow.</summary>
    public static string? Value
    {
        get => CorrelationId.Value;
        set => CorrelationId.Value = value;
    }
}
