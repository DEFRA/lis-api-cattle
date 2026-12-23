// <copyright file="LuisServiceCollectionExtensions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

using Defra.Livestock.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Registers the LUIS integration.
/// </summary>
public static class LuisServiceCollectionExtensions
{
    /// <summary>
    /// Adds the LUIS integration: the API client (<see cref="ILuisClient"/>, settings in <c>LuisApi</c>), the worker that
    /// downloads the export into the import FIFO queue (settings in <c>LuisQueue</c>), and the queue's consumer on the
    /// shared message bus. Nothing is downloaded while <c>LuisApi:BaseUrl</c> or <c>LuisQueue:QueueUrl</c> is empty.
    /// </summary>
    /// <remarks>
    /// The host registers the Postgres connection (<c>AddPostgres</c>), the SQS client, and the
    /// <see cref="ILuisTagImporter"/> that writes the tags.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The same collection, so calls can be chained.</returns>
    public static IServiceCollection AddLuisIntegration(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // The credentials are required only once LUIS is configured, so the service boots without the secrets.
        services.AddOptions<LuisApiOptions>()
            .Bind(configuration.GetSection(LuisApiOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(
                options => !options.IsConfigured || options.TokenRequest.Missing().Count == 0,
                $"{LuisApiOptions.SectionName}:TokenRequest needs UserId, Password and CallerId once {LuisApiOptions.SectionName}:BaseUrl is set.");

        // The client applies its own timeout.
        services.AddHttpClient<ILuisClient, LuisClient>(client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.TryAddSingleton(TimeProvider.System);

        var queue = configuration.GetSection(LuisQueueOptions.SectionName).Get<LuisQueueOptions>() ?? new LuisQueueOptions();
        services.Configure<LuisQueueOptions>(configuration.GetSection(LuisQueueOptions.SectionName));
        services.AddScoped<ILuisImportQueue, LuisImportQueue>();
        services.AddScoped<ILuisPollLock, PostgresLuisPollLock>();
        services.AddScoped<LuisExportPoller>();
        services.AddHostedService<LuisExportWorker>();
        services.AddMonitoredQueue("luis", queue.QueueUrl, queue.DeadLetterQueueUrl);

        return services.AddLivestockMessaging(bus =>
        {
            if (string.IsNullOrWhiteSpace(queue.QueueUrl))
            {
                return;
            }

            bus.AddSQSPublisher<ImportLuisTags>(queue.QueueUrl, ImportLuisTags.MessageType);

            if (!queue.EnableConsumer)
            {
                return;
            }

            bus.AddMessageHandler<ImportLuisTagsHandler, ImportLuisTags>(ImportLuisTags.MessageType);

            // One message group on a FIFO queue: one message at a time, in order.
            bus.AddSqsConsumer(queue.QueueUrl, new SqsConsumerOptions
            {
                MaxNumberOfConcurrentMessages = 1,
                WaitTimeSeconds = queue.WaitTimeSeconds,
                VisibilityTimeoutSeconds = queue.VisibilityTimeoutSeconds,
            });
        });
    }
}
