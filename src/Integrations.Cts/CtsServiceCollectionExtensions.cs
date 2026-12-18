// <copyright file="CtsServiceCollectionExtensions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

using Defra.Livestock.Integrations.Cts.Data;
using Defra.Livestock.Messaging;
using Defra.Livestock.Sdk.Storage.Postgres;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Registers the CTS integration.
/// </summary>
public static class CtsServiceCollectionExtensions
{
    /// <summary>
    /// Adds the CTS integration: the CTSWeb client (<see cref="ICtsWebClient"/>, settings in <c>CtsWeb</c>), its
    /// context on the <c>cts</c> schema, the subscriber that puts each cattle event on the CTS queue (settings in
    /// <c>CtsQueue</c>), and the queue's consumer on the shared message bus. The CTSWeb settings are validated when
    /// first used, so the service can boot before the CTS secrets are configured.
    /// </summary>
    /// <remarks>
    /// The host registers the Postgres connection (<c>AddPostgres</c>), the SQS client, and the
    /// <see cref="ICtsOutcomeRecorder"/> that records CTS's answers on LIS's records.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The same collection, so calls can be chained.</returns>
    public static IServiceCollection AddCtsIntegration(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<CtsWebOptions>()
            .Bind(configuration.GetSection(CtsWebOptions.SectionName))
            .ValidateDataAnnotations();

        // The client applies its own timeout.
        services.AddHttpClient<ICtsWebClient, CtsWebClient>(client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.TryAddSingleton(TimeProvider.System);
        services.AddPostgresDbContext<CtsDbContext>(PostgresConnectionType.ReadWrite);

        var queue = configuration.GetSection(CtsQueueOptions.SectionName).Get<CtsQueueOptions>() ?? new CtsQueueOptions();
        services.Configure<CtsQueueOptions>(configuration.GetSection(CtsQueueOptions.SectionName));
        services.AddScoped<ICtsQueue, CtsQueue>();
        services.AddScoped<CtsSubmitter>();
        services.AddScoped<CtsResultsFetcher>();
        services.AddScoped<ICattleEventSubscriber, CtsCattleEventSubscriber>();
        services.AddMonitoredQueue("cts", queue.QueueUrl, queue.DeadLetterQueueUrl);

        return services.AddLivestockMessaging(bus =>
        {
            if (string.IsNullOrWhiteSpace(queue.QueueUrl))
            {
                return;
            }

            bus.AddSQSPublisher<SubmitToCts>(queue.QueueUrl, SubmitToCts.MessageType);
            bus.AddSQSPublisher<FetchCtsResults>(queue.QueueUrl, FetchCtsResults.MessageType);

            if (!queue.EnableConsumer)
            {
                return;
            }

            bus.AddMessageHandler<SubmitToCtsHandler, SubmitToCts>(SubmitToCts.MessageType);
            bus.AddMessageHandler<FetchCtsResultsHandler, FetchCtsResults>(FetchCtsResults.MessageType);
            bus.AddSqsConsumer(queue.QueueUrl, new SqsConsumerOptions
            {
                MaxNumberOfConcurrentMessages = queue.MaxNumberOfConcurrentMessages,
                WaitTimeSeconds = queue.WaitTimeSeconds,
                VisibilityTimeoutSeconds = queue.VisibilityTimeoutSeconds,
            });
        });
    }
}
