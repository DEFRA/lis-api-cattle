// <copyright file="StrategyConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Configurations;

using Defra.Livestock.Api.Services;
using Defra.Livestock.Api.Services.Upstream;
using Defra.Livestock.Sdk.Strategies;

public static class StrategyConfiguration
{
    public static IServiceCollection AddStrategies(this IServiceCollection services)
    {
        services.AddStrategyFramework();

        services
            .AddRestStrategyFactory<CadsService, CadsApiOptions>((factory, context, options) =>
            {
                factory
                    .WithDefaultLogger(context.Logger)
                    .WithDefaultApiDescription("CADS bovine animals API")
                    .WithDefaultBaseUrl(options.Value.BaseUrl)
                    .WithDefaultApiKey(
                        () => !string.IsNullOrWhiteSpace(options.Value.GatewayApiKey),
                        options.Value.GatewayApiKey!)
                    .WithDefaultBasicAuth(options.Value.ClientId, options.Value.ClientSecret)
                    .WithDefaultJsonSerializerOptions(UpstreamJson.Options);
            })
            .AddRestStrategyFactory<KrdsService, KrdsApiOptions>((factory, context, options) =>
            {
                factory.WithDefaultLogger(context.Logger)
                    .WithDefaultApiDescription("KRDS API")
                    .WithDefaultBaseUrl(options.Value.BaseUrl)
                    .WithDefaultApiKey(
                        () => !string.IsNullOrWhiteSpace(options.Value.GatewayApiKey),
                        options.Value.GatewayApiKey!)
                    .WithDefaultBasicAuth(options.Value.ClientId, options.Value.ClientSecret)
                    .WithDefaultJsonSerializerOptions(UpstreamJson.Options);
            });

        // The CADS and KRDS circuit-breaker configurations intentionally mirror one another because each binds its own options type.
        // This file is excluded from Sonar duplication checks in src/Api/Directory.Build.props.
        services
            .AddCircuitBreakerStrategyFactory<CadsService, CadsApiOptions>((factory, context, policyFactory, options) =>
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
                        sf => sf.WithDefaultConsecutiveFailureThreshold(
                            options.Value.CircuitBreakerConsecutiveFailureThreshold!.Value))
                    .When(
                        options.Value.CircuitBreakerFailureRatio is > 0,
                        f => f.WithDefaultFailureRatio(
                            options.Value.CircuitBreakerFailureRatio!.Value));
            })
            .AddCircuitBreakerStrategyFactory<KrdsService, KrdsApiOptions>((factory, context, policyFactory, options) =>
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
                        sf => sf.WithDefaultConsecutiveFailureThreshold(
                            options.Value.CircuitBreakerConsecutiveFailureThreshold!.Value))
                    .When(
                        options.Value.CircuitBreakerFailureRatio is > 0,
                        f => f.WithDefaultFailureRatio(
                            options.Value.CircuitBreakerFailureRatio!.Value));
            });

        return services;
    }
}
