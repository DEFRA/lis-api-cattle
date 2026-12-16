// <copyright file="CadsApiOptions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cads;

using System.ComponentModel.DataAnnotations;

/// <summary>
/// Connection settings for the CADS API (faked by lis-fake-service until CADS is available).
/// </summary>
public sealed class CadsApiOptions
{
    public const string SectionName = "CadsApi";

    [Required]
    public string BaseUrl { get; init; } = string.Empty;

    [Required]
    public string ClientId { get; init; } = string.Empty;

    [Required]
    public string ClientSecret { get; init; } = string.Empty;

    /// <summary>
    /// Gets the CDP developer API key, sent as x-api-key, for calling CADS through the ephemeral-protected gateway
    /// from a developer machine. Leave empty in CDP, where services call each other directly.
    /// </summary>
    public string? GatewayApiKey { get; init; }

    /// <summary>
    /// Gets the CADS resource that births are posted to. The CADS contract is not yet agreed, so this is a placeholder.
    /// </summary>
    public string BirthsResource { get; init; } = "api/v1/births";

    /// <summary>
    /// Gets the CADS resource that moves are posted to. The CADS contract is not yet agreed, so this is a placeholder.
    /// </summary>
    public string MovesResource { get; init; } = "api/v1/moves";

    /// <summary>
    /// Gets the CADS resource that deaths are posted to. The CADS contract is not yet agreed, so this is a placeholder.
    /// </summary>
    public string DeathsResource { get; init; } = "api/v1/deaths";

    /// <summary>
    /// Gets the timeout in milliseconds for posting one notification to CADS.
    /// </summary>
    public int NotifyTimeout { get; init; } = 30_000;

    /// <summary>
    /// Gets the consecutive failure threshold for circuit breaker.
    /// </summary>
    public int? CircuitBreakerConsecutiveFailureThreshold { get; init; }

    /// <summary>
    /// Gets the failure ratio threshold for circuit breaker.
    /// </summary>
    public double? CircuitBreakerFailureRatio { get; init; }

    /// <summary>
    /// Gets the sampling duration in milliseconds for circuit breaker.
    /// </summary>
    public int? CircuitBreakerSamplingDuration { get; init; }

    /// <summary>
    /// Gets the minimum throughput for circuit breaker.
    /// </summary>
    public int? CircuitBreakerMinimumThroughput { get; init; }

    /// <summary>
    /// Gets the duration of break in milliseconds for circuit breaker.
    /// </summary>
    public int CircuitBreakerDurationOfBreak { get; init; } = 30_000;
}
