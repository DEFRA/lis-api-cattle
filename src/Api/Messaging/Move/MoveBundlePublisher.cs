// <copyright file="MoveBundlePublisher.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

using Amazon.Runtime;
using AWS.Messaging;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Extensions;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Sends accepted move bundles to the SQS queue in <c>AWS:Queues:Move:QueueUrl</c>, through the message bus.
/// </summary>
public partial class MoveBundlePublisher(
    IMessagePublisher messagePublisher,
    IOptions<AwsMessagingOptions> options,
    ILogger<MoveBundlePublisher> logger)
    : IMoveBundlePublisher
{
    private readonly IMessagePublisher messagePublisher = messagePublisher.ThrowIfNull();
    private readonly AwsSqsOptions queue = options.Value.GetQueue(SqsQueueNames.Move);

    /// <inheritdoc />
    public async Task PublishAsync(MoveBundleMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        // The bus has no route for the message when the queue is not configured, so say why rather than fail on that.
        if (string.IsNullOrWhiteSpace(queue.QueueUrl))
        {
            LogMoveBundleQueueIsNotConfigured(message.SubmissionId);
            throw new ServiceUnavailableException(
                "The move bundle queue is not configured.",
                new InvalidOperationException("AWS:Queues:Move:QueueUrl is not set."));
        }

        try
        {
            var response = await messagePublisher.PublishAsync(message, cancellationToken);
            LogEnqueuedMoveBundle(message.SubmissionId, response.MessageId ?? string.Empty);
        }
        catch (Exception ex) when (ex is AmazonServiceException or AmazonClientException or HttpRequestException
                                       or TimeoutException
                                   || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // SQS being unreachable is retryable for the caller, so it surfaces as 503 rather than 500.
            LogFailedToEnqueueMoveBundle(message.SubmissionId, ex);
            throw new ServiceUnavailableException("The move bundle could not be queued. Try again later.", ex);
        }
    }
}
