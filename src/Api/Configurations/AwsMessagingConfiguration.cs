// <copyright file="AwsMessagingConfiguration.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Configurations;

using Amazon;
using Amazon.SimpleNotificationService;
using Amazon.SQS;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Interfaces;
using Defra.Livestock.Api.Messaging;
using Defra.Livestock.Api.Messaging.Events;
using Defra.Livestock.Api.Messaging.Move;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Api.Validation;
using Defra.Livestock.Messaging;
using Defra.Livestock.Messaging.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

public static class AwsMessagingConfiguration
{
    public static IServiceCollection AddAwsMessagingServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AwsMessagingOptions>(configuration.GetSection(AwsMessagingOptions.SectionName));
        services.Configure<SubmissionValidationOptions>(configuration.GetSection(SubmissionValidationOptions.SectionName));

        var awsOptions = configuration.GetSection(AwsMessagingOptions.SectionName).Get<AwsMessagingOptions>() ?? new AwsMessagingOptions();

        services.AddSingleton<IAmazonSQS>(_ =>
        {
            var config = new AmazonSQSConfig();
            if (!string.IsNullOrWhiteSpace(awsOptions.Region))
            {
                config.RegionEndpoint = RegionEndpoint.GetBySystemName(awsOptions.Region);
            }

            if (awsOptions.UseLocalStack && !string.IsNullOrWhiteSpace(awsOptions.ServiceUrl))
            {
                // Setting ServiceURL clears RegionEndpoint, so the SDK would otherwise sign for us-east-1.
                config.ServiceURL = awsOptions.ServiceUrl;
                config.AuthenticationRegion = awsOptions.Region;
            }

            return new AmazonSQSClient(config);
        });

        services.AddSingleton<IAmazonSimpleNotificationService>(_ =>
        {
            var config = new AmazonSimpleNotificationServiceConfig();
            if (!string.IsNullOrWhiteSpace(awsOptions.Region))
            {
                config.RegionEndpoint = RegionEndpoint.GetBySystemName(awsOptions.Region);
            }

            if (awsOptions.UseLocalStack && !string.IsNullOrWhiteSpace(awsOptions.ServiceUrl))
            {
                // Setting ServiceURL clears RegionEndpoint, so the SDK would otherwise sign for us-east-1.
                config.ServiceURL = awsOptions.ServiceUrl;
                config.AuthenticationRegion = awsOptions.Region;
            }

            return new AmazonSimpleNotificationServiceClient(config);
        });

        services.AddScoped<ISubmissionMessagePublisher, SubmissionMessagePublisher>();
        services.AddScoped<ISubmissionValidationService>(serviceProvider =>
            new SubmissionValidationService(
                serviceProvider.GetRequiredService<CattleDbContext>(),
                serviceProvider.GetRequiredService<ICattleService>(),
                serviceProvider.GetRequiredService<IOptions<SubmissionValidationOptions>>(),
                serviceProvider.GetRequiredService<ILogger<SubmissionValidationService>>()));
        services.AddScoped<ISubmissionValidationQueueProcessor, SubmissionValidationQueueProcessor>();

        if (awsOptions.EnableBackgroundConsumer)
        {
            services.AddHostedService<SubmissionValidationBackgroundService>();
        }

        AddCattleEvents(services, awsOptions);
        AddRegistrationSubmission(services, awsOptions);
        AddMoveSubmission(services, awsOptions);

        return services;
    }

    // The births, deaths and moves LIS records are published to one SNS topic once each bundle is applied, which
    // CADS's queue subscribes to (Integrations.Cads). AWS.Messaging routes a message by its type alone, so CTS
    // (Integrations.Cts) cannot also handle the events in this process: it takes them as an ICattleEventSubscriber.
    private static void AddCattleEvents(IServiceCollection services, AwsMessagingOptions awsOptions)
    {
        services.AddScoped<ICattleEventPublisher, CattleEventPublisher>();
        services.AddLivestockMessaging(bus =>
        {
            if (string.IsNullOrWhiteSpace(awsOptions.CattleEventsTopicArn))
            {
                return;
            }

            bus.AddSNSPublisher<BirthsRecorded>(awsOptions.CattleEventsTopicArn, BirthsRecorded.MessageType);
            bus.AddSNSPublisher<MovesRecorded>(awsOptions.CattleEventsTopicArn, MovesRecorded.MessageType);
            bus.AddSNSPublisher<DeathsRecorded>(awsOptions.CattleEventsTopicArn, DeathsRecorded.MessageType);
        });
    }

    // LREG-925: bundles are queued by POST /v1/registrations, then stored in LIS by this consumer.
    private static void AddRegistrationSubmission(IServiceCollection services, AwsMessagingOptions awsOptions)
    {
        services.AddScoped<IRegistrationBundlePublisher, RegistrationBundlePublisher>();
        services.AddScoped<IRegistrationBundleHandler, RegistrationBundleHandler>();
        services.TryAddSingleton(TimeProvider.System);

        AddQueue<RegistrationBundleMessage, RegistrationBundleMessageHandler>(
            services, awsOptions, SqsQueueNames.Registration, RegistrationBundleMessage.MessageType);
    }

    // LREG-1061: move bundles from the cattle-move BFF are queued by POST /v1/moves, then applied to LIS by this
    // consumer.
    private static void AddMoveSubmission(IServiceCollection services, AwsMessagingOptions awsOptions)
    {
        services.AddScoped<IMoveBundlePublisher, MoveBundlePublisher>();
        services.AddScoped<IMoveBundleHandler, MoveBundleHandler>();

        AddQueue<MoveBundleMessage, MoveBundleMessageHandler>(
            services, awsOptions, SqsQueueNames.Move, MoveBundleMessage.MessageType);
    }

    // Puts one queue on the shared message bus (Defra.Livestock.Messaging): messages of TMessage are published to it,
    // and, when this instance consumes it, the bus polls it and calls THandler for each message.
    private static void AddQueue<TMessage, THandler>(
        IServiceCollection services, AwsMessagingOptions awsOptions, string queueName, string messageType)
        where TMessage : class
        where THandler : MessageHandler<TMessage>
    {
        // The bus is added even without a queue URL, so the publisher resolves and reports the queue as not configured.
        var queue = awsOptions.GetQueue(queueName);
        services.AddLivestockMessaging(bus =>
        {
            if (string.IsNullOrWhiteSpace(queue.QueueUrl))
            {
                return;
            }

            bus.AddSQSPublisher<TMessage>(queue.QueueUrl, messageType);

            if (!awsOptions.EnableBackgroundConsumer || !queue.EnableConsumer)
            {
                return;
            }

            bus.AddMessageHandler<THandler, TMessage>(messageType);
            bus.AddSqsConsumer(queue.QueueUrl, new SqsConsumerOptions
            {
                MaxNumberOfConcurrentMessages = awsOptions.MaxNumberOfMessages,
                WaitTimeSeconds = awsOptions.WaitTimeSeconds,
                VisibilityTimeoutSeconds = queue.VisibilityTimeoutSeconds,
            });
        });
    }
}
