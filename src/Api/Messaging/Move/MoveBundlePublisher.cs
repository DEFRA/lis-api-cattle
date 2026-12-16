// <copyright file="MoveBundlePublisher.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

using System.Text.Json;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Extensions;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Sends accepted move bundles to the SQS queue in <c>AWS:Queues:Move:QueueUrl</c>.
/// </summary>
public partial class MoveBundlePublisher(
    IAmazonSQS sqsClient,
    IOptions<AwsMessagingOptions> options,
    ILogger<MoveBundlePublisher> logger)
    : IMoveBundlePublisher
{
    /// <summary>The JSON options shared by the publisher and the queue worker.</summary>
    public static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly IAmazonSQS sqsClient = sqsClient.ThrowIfNull();
    private readonly AwsSqsOptions queue = options.Value.GetQueue(SqsQueueNames.Move);

    /// <inheritdoc />
    public async Task PublishAsync(MoveBundleMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (string.IsNullOrWhiteSpace(queue.QueueUrl))
        {
            LogMoveBundleQueueIsNotConfigured(message.SubmissionId);
            throw new ServiceUnavailableException(
                "The move bundle queue is not configured.",
                new InvalidOperationException("AWS:Queues:Move:QueueUrl is not set."));
        }

        var request = new SendMessageRequest
        {
            QueueUrl = queue.QueueUrl,
            MessageBody = JsonSerializer.Serialize(message, SerializerOptions),
        };

        if (!string.IsNullOrWhiteSpace(message.CorrelationId))
        {
            request.MessageAttributes = new Dictionary<string, MessageAttributeValue>
            {
                [MoveBundleMessage.CorrelationIdAttribute] =
                    new() { DataType = "String", StringValue = message.CorrelationId },
            };
        }

        try
        {
            var response = await sqsClient.SendMessageAsync(request, cancellationToken);
            LogEnqueuedMoveBundle(message.SubmissionId, response.MessageId);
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
