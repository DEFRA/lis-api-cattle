// <copyright file="HealthService.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Services;

using System.Diagnostics;
using Amazon.SQS;
using Amazon.SQS.Model;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Interfaces;
using Defra.Livestock.Api.Jobs;
using Defra.Livestock.Api.Models;
using Defra.Livestock.Messaging;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;

public partial class HealthService(
    ILogger<HealthService> logger,
    CattleDbContext dbContext,
    IAmazonSQS sqsClient,
    ISchedulerFactory schedulerFactory,
    IOptions<AwsMessagingOptions> awsOptions,
    IOptions<CtsPollingJobOptions> ctsJobOptions,
    TimeSpan? checkTimeout = null,
    IEnumerable<MonitoredQueue>? monitoredQueues = null)
    : IHealthService
{
    private static readonly TimeSpan DefaultCheckTimeout = TimeSpan.FromSeconds(10);
    private readonly CattleDbContext dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    private readonly IAmazonSQS sqsClient = sqsClient ?? throw new ArgumentNullException(nameof(sqsClient));
    private readonly ISchedulerFactory schedulerFactory = schedulerFactory ?? throw new ArgumentNullException(nameof(schedulerFactory));
    private readonly AwsMessagingOptions awsOptions = awsOptions?.Value ?? throw new ArgumentNullException(nameof(awsOptions));
    private readonly CtsPollingJobOptions ctsJobOptions = ctsJobOptions?.Value ?? throw new ArgumentNullException(nameof(ctsJobOptions));
    private readonly ILogger<HealthService> logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly TimeSpan checkTimeout = checkTimeout ?? DefaultCheckTimeout;

    public async Task<HealthCheckResponse> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var entries = new Dictionary<string, ComponentHealthResult>();

        var dbTask = CheckDatabaseHealthAsync(cancellationToken);
        var queueTask = CheckQueueHealthAsync(cancellationToken);
        var bundleQueuesTask = CheckBundleQueuesHealthAsync(cancellationToken);
        var quartzTask = CheckQuartzHealthAsync(cancellationToken);

        await Task.WhenAll(dbTask, queueTask, bundleQueuesTask, quartzTask);

        entries["database"] = await dbTask;
        entries["queue"] = await queueTask;
        foreach (var (key, result) in await bundleQueuesTask)
        {
            entries[key] = result;
        }

        entries["quartz"] = await quartzTask;

        stopwatch.Stop();

        var isHealthy = entries.Values.All(e => e.Status == nameof(HealthStatus.Healthy));
        var isDegraded = entries.Values.Any(e => e.Status == nameof(HealthStatus.Degraded));

        string overallStatus;

        if (isHealthy)
        {
            overallStatus = nameof(HealthStatus.Healthy);
        }
        else if (isDegraded)
        {
            overallStatus = nameof(HealthStatus.Degraded);
        }
        else
        {
            overallStatus = nameof(HealthStatus.Unhealthy);
        }

        return new HealthCheckResponse(overallStatus, stopwatch.Elapsed, entries);
    }

    public async Task<ComponentHealthResult> CheckDatabaseHealthAsync(CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();

        using var timeoutCts = new CancellationTokenSource(checkTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            var canConnect = await dbContext.Database.CanConnectAsync(linkedCts.Token);

            stopwatch.Stop();

            if (canConnect)
            {
                return new ComponentHealthResult(
                    nameof(HealthStatus.Healthy),
                    "PostgreSQL database connection is healthy.",
                    stopwatch.Elapsed);
            }

            return new ComponentHealthResult(
                nameof(HealthStatus.Unhealthy),
                "Cannot connect to the PostgreSQL database.",
                stopwatch.Elapsed);
        }
        catch (OperationCanceledException ex) when (timeoutCts.IsCancellationRequested &&
                                                    !cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();

            LogDatabaseHealthCheckTimedOut(checkTimeout, ex);

            return new ComponentHealthResult(
                nameof(HealthStatus.Unhealthy),
                $"Database health check timed out after {checkTimeout.TotalSeconds}s.",
                stopwatch.Elapsed);
        }
        catch (Exception ex)
        {
            stopwatch.Stop();

            LogDatabaseHealthCheckFailed(ex);

            return new ComponentHealthResult(
                nameof(HealthStatus.Unhealthy),
                $"Database health check failed: {ex.Message}",
                stopwatch.Elapsed);
        }
    }

    /// <summary>
    /// Checks the submission validation queue (<c>AWS:SubmissionValidationQueueUrl</c>).
    /// </summary>
    public Task<ComponentHealthResult> CheckQueueHealthAsync(CancellationToken cancellationToken = default) =>
        CheckSqsQueueAsync(awsOptions.SubmissionValidationQueueUrl, cancellationToken);

    /// <summary>
    /// Checks every bundle queue: each name in <see cref="SqsQueueNames"/>, plus any other key under
    /// <c>AWS:Queues</c>, and every queue an integration registered as a <see cref="MonitoredQueue"/>. Each result is
    /// keyed <c>queue:{name}</c>, in lower case. A queue whose dead-letter queue holds messages, or cannot be checked,
    /// is Degraded.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, ComponentHealthResult>> CheckBundleQueuesHealthAsync(
        CancellationToken cancellationToken = default)
    {
        var queues = new[] { SqsQueueNames.Registration, SqsQueueNames.Move }
            .Concat(awsOptions.Queues.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => (Name: name.ToLowerInvariant(), Queue: awsOptions.GetQueue(name)))
            .Concat((monitoredQueues ?? []).Select(q => (q.Name, Queue: new AwsSqsOptions { QueueUrl = q.QueueUrl, DeadLetterQueueUrl = q.DeadLetterQueueUrl })))
            .DistinctBy(q => q.Name)
            .ToList();

        var results = await Task.WhenAll(queues.Select(q => CheckBundleQueueAsync(q.Queue, cancellationToken)));

        return queues
            .Select((q, index) => (Key: $"queue:{q.Name}", Result: results[index]))
            .ToDictionary(entry => entry.Key, entry => entry.Result);
    }

    public async Task<ComponentHealthResult> CheckQuartzHealthAsync(CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();

        using var timeoutCts = new CancellationTokenSource(checkTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            var scheduler = await schedulerFactory.GetScheduler(linkedCts.Token);

            if (scheduler == null)
            {
                stopwatch.Stop();

                return new ComponentHealthResult(
                    nameof(HealthStatus.Unhealthy),
                    "Quartz scheduler instance could not be obtained.",
                    stopwatch.Elapsed);
            }

            if (IsQuartzSchedulerShuttingDown(scheduler))
            {
                stopwatch.Stop();

                return new ComponentHealthResult(
                    nameof(HealthStatus.Unhealthy),
                    "Quartz scheduler is shutdown.",
                    stopwatch.Elapsed,
                    new Dictionary<string, object>
                    {
                        ["schedulerName"] = scheduler.SchedulerName,
                        ["status"] = scheduler.Status.ToString(),
                    });
            }

            var jobKey = new JobKey(nameof(CtsBundlePollingJob));
            var jobExists = await scheduler.Exists(jobKey, linkedCts.Token);

            var triggers = await scheduler.QueryTriggers(new TriggerQuery { Job = jobKey }, linkedCts.Token);
            var triggerList = triggers.Items;

            var data = new Dictionary<string, object>
            {
                ["schedulerName"] = scheduler.SchedulerName,
                ["schedulerInstanceId"] = scheduler.SchedulerInstanceId,
                ["status"] = scheduler.Status.ToString(),
                ["jobEnabled"] = ctsJobOptions.Enabled,
                ["jobExists"] = jobExists,
                ["triggersCount"] = triggerList.Count,
            };

            if (ctsJobOptions.Enabled && !jobExists)
            {
                stopwatch.Stop();

                return new ComponentHealthResult(
                    nameof(HealthStatus.Unhealthy),
                    $"Quartz background job '{nameof(CtsBundlePollingJob)}' is enabled in options but not registered in scheduler.",
                    stopwatch.Elapsed,
                    data);
            }

            if (ctsJobOptions.Enabled && triggerList.Count == 0)
            {
                stopwatch.Stop();

                return new ComponentHealthResult(
                    nameof(HealthStatus.Degraded),
                    $"Quartz background job '{nameof(CtsBundlePollingJob)}' is registered but has no triggers scheduled.",
                    stopwatch.Elapsed,
                    data);
            }

            if (triggerList.Count > 0)
            {
                var trigger = triggerList[0];
                var triggerState = trigger.State;
                var nextFireTimeUtc = trigger.NextFireTimeUtc;

                data["triggerKey"] = trigger.Key.ToString();
                data["triggerState"] = triggerState.ToString();

                AddDataIfNotNull(data, "nextFireTimeUtc", nextFireTimeUtc?.ToString("o"));

                if (triggerState == TriggerState.Error)
                {
                    stopwatch.Stop();

                    return new ComponentHealthResult(
                        nameof(HealthStatus.Unhealthy),
                        $"Quartz background trigger '{trigger.Key}' is in Error state.",
                        stopwatch.Elapsed,
                        data);
                }

                if (triggerState == TriggerState.Paused)
                {
                    stopwatch.Stop();

                    return new ComponentHealthResult(
                        nameof(HealthStatus.Degraded),
                        $"Quartz background trigger '{trigger.Key}' is Paused.",
                        stopwatch.Elapsed,
                        data);
                }
            }

            stopwatch.Stop();

            var description = ctsJobOptions.Enabled
                ? $"Quartz scheduler is healthy and '{nameof(CtsBundlePollingJob)}' is scheduled."
                : "Quartz scheduler is healthy (background job is disabled by configuration).";

            return new ComponentHealthResult(
                nameof(HealthStatus.Healthy),
                description,
                stopwatch.Elapsed,
                data);
        }
        catch (OperationCanceledException ex) when (timeoutCts.IsCancellationRequested &&
                                                    !cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();

            LogQuartzHealthCheckTimedOut(checkTimeout, ex);

            return new ComponentHealthResult(
                nameof(HealthStatus.Unhealthy),
                $"Quartz health check timed out after {checkTimeout.TotalSeconds}s.",
                stopwatch.Elapsed);
        }
        catch (Exception ex)
        {
            stopwatch.Stop();

            LogQuartzHealthCheckFailed(ex);

            return new ComponentHealthResult(
                nameof(HealthStatus.Unhealthy),
                $"Quartz health check failed: {ex.Message}",
                stopwatch.Elapsed);
        }
    }

    private static bool IsQuartzSchedulerShuttingDown(IScheduler scheduler)
    {
        return scheduler.Status is SchedulerStatus.Shutdown or SchedulerStatus.ShuttingDown;
    }

    private static void AddDataIfNotNull(Dictionary<string, object> data, string key, object? value)
    {
        if (value != null)
        {
            data[key] = value;
        }
    }

    private static string ExtractQueueName(string queueUrl)
    {
        if (string.IsNullOrWhiteSpace(queueUrl))
        {
            return string.Empty;
        }

        var trimmed = queueUrl.TrimEnd('/');
        var lastSlashIndex = trimmed.LastIndexOf('/');
        return lastSlashIndex >= 0 ? trimmed[(lastSlashIndex + 1)..] : trimmed;
    }

    private async Task<ComponentHealthResult> CheckBundleQueueAsync(AwsSqsOptions queue, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(queue.DeadLetterQueueUrl))
        {
            return await CheckSqsQueueAsync(queue.QueueUrl, cancellationToken);
        }

        var queueTask = CheckSqsQueueAsync(queue.QueueUrl, cancellationToken);
        var deadLetterTask = CheckSqsQueueAsync(queue.DeadLetterQueueUrl, cancellationToken);
        await Task.WhenAll(queueTask, deadLetterTask);

        var result = await queueTask;
        var deadLetter = await deadLetterTask;

        // An unhealthy or skipped queue is reported as it is: the dead-letter queue adds nothing to that.
        if (result.Status != nameof(HealthStatus.Healthy) || result.Data == null)
        {
            return result;
        }

        var data = new Dictionary<string, object>(result.Data)
        {
            ["deadLetterQueueUrl"] = deadLetter.Data?.GetValueOrDefault("queueUrl") ?? queue.DeadLetterQueueUrl,
        };

        if (deadLetter.Status != nameof(HealthStatus.Healthy))
        {
            return result with
            {
                Status = nameof(HealthStatus.Degraded),
                Description = $"SQS queue is healthy, but its dead-letter queue could not be checked: {deadLetter.Description}",
                Data = data,
            };
        }

        var deadLetterCount = deadLetter.Data?.GetValueOrDefault("approximateNumberOfMessages") as int? ?? 0;
        data["deadLetterApproximateNumberOfMessages"] = deadLetterCount;

        if (deadLetterCount > 0)
        {
            LogDeadLetterQueueHasMessages(queue.DeadLetterQueueUrl, deadLetterCount);

            return result with
            {
                Status = nameof(HealthStatus.Degraded),
                Description = $"SQS queue is healthy, but its dead-letter queue holds {deadLetterCount} message(s). See docs/messaging.md.",
                Data = data,
            };
        }

        return result with
        {
            Description = "SQS queue and its dead-letter queue are healthy and accessible.",
            Data = data,
        };
    }

    private async Task<ComponentHealthResult> CheckSqsQueueAsync(string queueUrl, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        if (string.IsNullOrWhiteSpace(queueUrl))
        {
            stopwatch.Stop();

            return new ComponentHealthResult(
                nameof(HealthStatus.Healthy),
                "Queue health check skipped: No queue URL configured.",
                stopwatch.Elapsed);
        }

        using var timeoutCts = new CancellationTokenSource(checkTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            var queueName = ExtractQueueName(queueUrl);
            var effectiveQueueUrl = await ResolveQueueUrlAsync(queueUrl, queueName, linkedCts.Token);

            GetQueueAttributesResponse attributesResponse;

            try
            {
                var request = new GetQueueAttributesRequest { QueueUrl = effectiveQueueUrl, AttributeNames = ["All"], };

                attributesResponse = await sqsClient.GetQueueAttributesAsync(request, linkedCts.Token);
            }
            catch (QueueDoesNotExistException) when (!string.IsNullOrWhiteSpace(queueName))
            {
                // Fall back: resolve URL via GetQueueUrlAsync in case configured URL host differed from client host
                var urlResponse =
                    await sqsClient.GetQueueUrlAsync(
                        new GetQueueUrlRequest { QueueName = queueName },
                        linkedCts.Token);
                effectiveQueueUrl = urlResponse.QueueUrl;

                attributesResponse = await sqsClient.GetQueueAttributesAsync(
                    new GetQueueAttributesRequest { QueueUrl = effectiveQueueUrl, AttributeNames = ["All"], },
                    linkedCts.Token);
            }

            stopwatch.Stop();

            var messageCount =
                attributesResponse.Attributes != null &&
                attributesResponse.Attributes.TryGetValue(
                    QueueAttributeName.ApproximateNumberOfMessages,
                    out var countStr) &&
                int.TryParse(countStr, out var count)
                    ? count
                    : 0;

            return new ComponentHealthResult(
                nameof(HealthStatus.Healthy),
                "SQS queue is healthy and accessible.",
                stopwatch.Elapsed,
                new Dictionary<string, object>
                {
                    ["queueUrl"] = effectiveQueueUrl,
                    ["approximateNumberOfMessages"] = messageCount,
                });
        }
        catch (OperationCanceledException ex) when (timeoutCts.IsCancellationRequested &&
                                                    !cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();

            LogQueueHealthCheckTimedOut(queueUrl, checkTimeout, ex);

            return new ComponentHealthResult(
                nameof(HealthStatus.Unhealthy),
                $"Queue health check timed out after {checkTimeout.TotalSeconds}s.",
                stopwatch.Elapsed,
                new Dictionary<string, object> { ["queueUrl"] = queueUrl });
        }
        catch (Exception ex)
        {
            stopwatch.Stop();

            LogQueueHealthCheckFailed(queueUrl, ex);

            return new ComponentHealthResult(
                nameof(HealthStatus.Unhealthy),
                $"Queue health check failed: {ex.Message}",
                stopwatch.Elapsed,
                new Dictionary<string, object> { ["queueUrl"] = queueUrl });
        }
    }

    private async Task<string> ResolveQueueUrlAsync(
        string configuredUrl,
        string queueName,
        CancellationToken cancellationToken)
    {
        if (configuredUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            configuredUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(queueName))
        {
            return configuredUrl;
        }

        var getUrlResponse =
            await sqsClient.GetQueueUrlAsync(
                new GetQueueUrlRequest { QueueName = queueName },
                cancellationToken);
        return getUrlResponse.QueueUrl;
    }
}
