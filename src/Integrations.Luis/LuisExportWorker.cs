// <copyright file="LuisExportWorker.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

using System.Globalization;
using Defra.Livestock.Messaging.Correlation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Downloads the LUIS export on start-up and then every <see cref="LuisApiOptions.PollIntervalMinutes"/>. Every
/// instance runs the worker; the <see cref="ILuisPollLock"/> lets only one download at a time. Each download has its own
/// correlation ID, which its queued messages carry to the importer.
/// </summary>
public sealed partial class LuisExportWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<LuisApiOptions> apiOptions,
    IOptions<LuisQueueOptions> queueOptions,
    TimeProvider timeProvider,
    ILogger<LuisExportWorker> logger)
    : BackgroundService
{
    /// <summary>Downloads the export once, unless another instance is downloading it.</summary>
    /// <param name="cancellationToken">Cancelled when the service stops.</param>
    /// <returns>What the download took, or <see langword="null"/> when it did not run or failed.</returns>
    public async Task<LuisExportRun?> RunOnceAsync(CancellationToken cancellationToken)
    {
        CorrelationIdContext.Value = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var pollLock = scope.ServiceProvider.GetRequiredService<ILuisPollLock>();

            await using var held = await pollLock.TryAcquireAsync(cancellationToken);
            if (held is null)
            {
                LogAnotherInstanceIsDownloading();
                return null;
            }

            var run = await scope.ServiceProvider.GetRequiredService<LuisExportPoller>().RunAsync(cancellationToken);
            LogDownloaded(run.Pages, run.Tags);
            return run;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            LogDownloadFailed(ex);
            return null;
        }
        finally
        {
            CorrelationIdContext.Value = null;
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LuisApiOptions api;
        try
        {
            api = apiOptions.Value;
        }
        catch (OptionsValidationException ex)
        {
            // Settings that fail validation stop the downloads, not the service.
            LogSettingsInvalid(ex);
            return;
        }

        if (!api.EnablePoller || !api.IsConfigured || string.IsNullOrWhiteSpace(queueOptions.Value.QueueUrl))
        {
            LogNotDownloading();
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(api.PollIntervalMinutes), timeProvider);

        try
        {
            do
            {
                await RunOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping.
        }
    }

    [LoggerMessage(LogLevel.Information, "The LUIS export is not downloaded by this instance: the poller is turned off, or LuisApi:BaseUrl or LuisQueue:QueueUrl is not set")]
    private partial void LogNotDownloading();

    [LoggerMessage(LogLevel.Error, "The LUIS export is not downloaded: the LuisApi settings are not valid")]
    private partial void LogSettingsInvalid(Exception exception);

    [LoggerMessage(LogLevel.Debug, "Another instance is downloading the LUIS export")]
    private partial void LogAnotherInstanceIsDownloading();

    [LoggerMessage(LogLevel.Information, "LUIS export downloaded: {Pages} pages, {Tags} tag records queued")]
    private partial void LogDownloaded(int pages, int tags);

    [LoggerMessage(LogLevel.Error, "The LUIS export download failed; the next run tries again")]
    private partial void LogDownloadFailed(Exception exception);
}
