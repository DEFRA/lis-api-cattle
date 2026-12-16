// <copyright file="AwsMessagingOptions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Configurations;

public class AwsMessagingOptions
{
    public const string SectionName = "AWS";

    public string Region { get; set; } = "eu-west-2";

    public string? ServiceUrl { get; set; }

    public bool UseLocalStack { get; set; }

    public string SubmissionValidationQueueUrl { get; set; } = string.Empty;

    public string? SubmissionValidationTopicArn { get; set; }

    public bool EnableBackgroundConsumer { get; set; } = true;

    public int PollingIntervalSeconds { get; set; } = 10;

    public int MaxNumberOfMessages { get; set; } = 10;

    public int WaitTimeSeconds { get; set; } = 5;

    // The bundle queues, keyed by a name in SqsQueueNames. A dictionary rather than an array, so each queue is set
    // by name (AWS__Queues__Move__QueueUrl) and appsettings.json defaults merge with CDP settings by key, not index.
    public Dictionary<string, AwsSqsOptions> Queues { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the settings for the named queue, or the defaults (with no URL) when it is not configured.
    /// </summary>
    /// <param name="name">A name from <see cref="SqsQueueNames"/>.</param>
    /// <returns>The queue's settings.</returns>
    public AwsSqsOptions GetQueue(string name)
    {
        foreach (var (key, queue) in Queues)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase) && queue is not null)
            {
                return queue;
            }
        }

        return new AwsSqsOptions();
    }
}
