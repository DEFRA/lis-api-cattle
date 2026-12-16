// <copyright file="MessagingServiceCollectionExtensions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging;

using System.Text.Json;
using AWS.Messaging.Configuration;
using Defra.Livestock.Messaging.Correlation;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Sets up the one way the cattle services publish and handle messages: AWS.Messaging, with the correlation ID carried
/// on every message.
/// </summary>
public static class MessagingServiceCollectionExtensions
{
    /// <summary>The source written on every message envelope.</summary>
    public const string MessageSource = "/defra/livestock/cattle";

    /// <summary>
    /// Adds the message bus. Each publisher, SQS poller and handler is added through <paramref name="configure"/>.
    /// The SQS and SNS clients are taken from the container, so register them first (LocalStack in development).
    /// </summary>
    /// <remarks>
    /// Each module (registration, move, and later each integration assembly) calls this for its own queues. The calls
    /// add to one bus: AWS.Messaging keeps one configuration and one poller service however often it is added. The
    /// settings every message shares are applied on the first call only.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Adds the publishers, pollers and handlers.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddLivestockMessaging(this IServiceCollection services, Action<IMessageBusBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        // AWS.Messaging registers its configuration on the first call, so its absence marks the first call.
        var first = !services.Any(d => d.ServiceType == typeof(IMessageConfiguration));

        services.AddAWSMessageBus(bus =>
        {
            if (first)
            {
                bus.AddMessageSource(MessageSource);
                bus.ConfigureSerializationOptions(options =>
                    options.SystemTextJsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web));
                bus.AddSerializationCallback(new CorrelationIdSerializationCallback());
            }

            configure(bus);
        });

        return services;
    }
}
