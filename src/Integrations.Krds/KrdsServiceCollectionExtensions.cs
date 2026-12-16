// <copyright file="KrdsServiceCollectionExtensions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Krds;

using System.Text.Json;
using Defra.Livestock.Sdk.Strategies;
using Defra.Livestock.Sdk.Strategies.Context;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Adds the KRDS integration: its options, its REST and circuit-breaker strategies, and <see cref="IKrdsClient"/>.
/// </summary>
public static class KrdsServiceCollectionExtensions
{
    // KRDS payloads are camelCase; the strategies SDK defaults to snake_case.
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Adds the KRDS integration with its options bound from the <c>KrdsApiOptions</c> section. The options are
    /// validated when first used rather than on start-up, so the service can boot (and answer /health) before the
    /// KRDS secrets are configured. Register the strategies SDK's REST HTTP client first.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration holding the <c>KrdsApi</c> section.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddKrdsIntegration(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<KrdsApiOptions>()
            .Bind(configuration.GetSection(KrdsApiOptions.SectionName))
            .ValidateDataAnnotations();

        return services.AddKrdsClient();
    }

    /// <summary>
    /// Adds <see cref="IKrdsClient"/> and its strategies, for options registered by the caller.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddKrdsClient(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The framework is shared with the API's other upstream calls, and adding it twice duplicates some of its
        // registrations, so it is added only when nothing has added it yet.
        if (!services.Any(d => d.ServiceType == typeof(IOperatorContext)))
        {
            services.AddStrategyFramework();
        }

        services
            .AddRestStrategyFactory<KrdsClient, KrdsApiOptions>((factory, context, options) =>
            {
                factory.WithDefaultLogger(context.Logger)
                    .WithDefaultApiDescription("KRDS API")
                    .WithDefaultBaseUrl(options.Value.BaseUrl)
                    .WithDefaultApiKey(
                        () => !string.IsNullOrWhiteSpace(options.Value.GatewayApiKey),
                        options.Value.GatewayApiKey!)
                    .WithDefaultBasicAuth(options.Value.ClientId, options.Value.ClientSecret)
                    .WithDefaultJsonSerializerOptions(JsonOptions);
            })
            .AddCircuitBreakerStrategyFactory<KrdsClient, KrdsApiOptions>((factory, context, policyFactory, options) =>
            {
                factory
                    .WithDefaultLogger(context.Logger)
                    .WithDefaultPolicy(policyFactory.CreateHttpPolicy())
                    .WithDefaultDurationOfBreak(options.Value.CircuitBreakerDurationOfBreak)
                    .When(
                        options.Value.CircuitBreakerSamplingDuration is > 0,
                        f => f.WithDefaultSamplingDuration(options.Value.CircuitBreakerSamplingDuration!.Value))
                    .When(
                        options.Value.CircuitBreakerMinimumThroughput is > 0,
                        f => f.WithDefaultMinimumThroughput(options.Value.CircuitBreakerMinimumThroughput!.Value))
                    .When(
                        options.Value.CircuitBreakerConsecutiveFailureThreshold is > 0,
                        f => f.WithDefaultConsecutiveFailureThreshold(
                            options.Value.CircuitBreakerConsecutiveFailureThreshold!.Value))
                    .When(
                        options.Value.CircuitBreakerFailureRatio is > 0,
                        f => f.WithDefaultFailureRatio(options.Value.CircuitBreakerFailureRatio!.Value));
            });

        services.AddScoped<IKrdsClient, KrdsClient>();

        return services;
    }
}
