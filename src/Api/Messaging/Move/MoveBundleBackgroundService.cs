// <copyright file="MoveBundleBackgroundService.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

using Defra.Livestock.Api.Configurations;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Polls the move bundle queue for as long as the service runs.
/// </summary>
public partial class MoveBundleBackgroundService(
    IMoveBundleQueueProcessor processor,
    IOptions<AwsMessagingOptions> options,
    ILogger<MoveBundleBackgroundService> logger)
    : BackgroundService
{
    private readonly IMoveBundleQueueProcessor processor = processor ?? throw new ArgumentNullException(nameof(processor));
    private readonly AwsMessagingOptions options = options.Value;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogMoveBundleConsumerStarted();
        var idleDelay = TimeSpan.FromSeconds(Math.Max(1, options.PollingIntervalSeconds));

        while (!stoppingToken.IsCancellationRequested)
        {
            int handled;
            try
            {
                handled = await processor.ProcessMessagesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogUnhandledErrorInMoveBundleConsumer(ex);
                handled = 0;
            }

            // Keep reading while there is work; wait between polls only when the queue was empty.
            if (handled == 0)
            {
                try
                {
                    await Task.Delay(idleDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        LogMoveBundleConsumerStopped();
    }
}
