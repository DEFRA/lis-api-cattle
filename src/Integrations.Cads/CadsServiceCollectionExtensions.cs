// <copyright file="CadsServiceCollectionExtensions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cads;

using System.Text.Json;
using Defra.Livestock.Messaging;
using Defra.Livestock.Messaging.Contracts;
using Defra.Livestock.Sdk.Strategies;
using Defra.Livestock.Sdk.Strategies.Context;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Adds the CADS integration: <see cref="ICadsClient"/> and its strategies, and the consumer of the CADS notification
/// queue on the shared message bus.
/// </summary>
public static class CadsServiceCollectionExtensions
{
    // CADS payloads are camelCase; the strategies SDK defaults to snake_case.
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Adds the CADS integration, with its options bound from the <c>CadsApi</c> and <c>CadsNotifications</c>
    /// sections. The CADS options are validated when first used rather than on start-up, so the service can boot
    /// (and answer /health) before the CADS secrets are configured. Register the SQS client and the strategies SDK's
    /// REST HTTP client first.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddCadsIntegration(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<CadsApiOptions>()
            .Bind(configuration.GetSection(CadsApiOptions.SectionName))
            .ValidateDataAnnotations();
        services.AddCadsClient();

        var notifications = configuration.GetSection(CadsNotificationOptions.SectionName).Get<CadsNotificationOptions>()
                            ?? new CadsNotificationOptions();
        services.AddMonitoredQueue("cads-notifications", notifications.QueueUrl, notifications.DeadLetterQueueUrl);
        return services.AddLivestockMessaging(bus =>
        {
            if (string.IsNullOrWhiteSpace(notifications.QueueUrl) || !notifications.EnableConsumer)
            {
                return;
            }

            bus.AddMessageHandler<BirthsRecordedHandler, BirthsRecorded>(BirthsRecorded.MessageType);
            bus.AddMessageHandler<MovesRecordedHandler, MovesRecorded>(MovesRecorded.MessageType);
            bus.AddMessageHandler<DeathsRecordedHandler, DeathsRecorded>(DeathsRecorded.MessageType);
            bus.AddSqsConsumer(notifications.QueueUrl, new SqsConsumerOptions
            {
                MaxNumberOfConcurrentMessages = notifications.MaxNumberOfConcurrentMessages,
                WaitTimeSeconds = notifications.WaitTimeSeconds,
                VisibilityTimeoutSeconds = notifications.VisibilityTimeoutSeconds,
            });
        });
    }

    /// <summary>
    /// Adds <see cref="ICadsClient"/> and its strategies, for options registered by the caller.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddCadsClient(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The framework is shared with the other upstream integrations, and adding it twice duplicates some of its
        // registrations, so it is added only when nothing has added it yet.
        if (!services.Any(d => d.ServiceType == typeof(IOperatorContext)))
        {
            services.AddStrategyFramework();
        }

        services
            .AddRestStrategyFactory<CadsClient, CadsApiOptions>((factory, context, options) =>
            {
                factory.WithDefaultLogger(context.Logger)
                    .WithDefaultApiDescription("CADS API")
                    .WithDefaultBaseUrl(options.Value.BaseUrl)
                    .WithDefaultApiKey(
                        () => !string.IsNullOrWhiteSpace(options.Value.GatewayApiKey),
                        options.Value.GatewayApiKey!)
                    .WithDefaultBasicAuth(options.Value.ClientId, options.Value.ClientSecret)
                    .WithDefaultJsonSerializerOptions(JsonOptions);
            })
            .AddCircuitBreakerStrategyFactory<CadsClient, CadsApiOptions>((factory, context, policyFactory, options) =>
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

        services.AddScoped<ICadsClient, CadsClient>();

        return services;
    }
}
