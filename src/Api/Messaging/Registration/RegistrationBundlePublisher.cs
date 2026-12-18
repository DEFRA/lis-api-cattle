// <copyright file="RegistrationBundlePublisher.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Registration;

using Amazon.Runtime;
using AWS.Messaging;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Extensions;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Sends accepted registration bundles to the SQS queue in <c>AWS:Queues:Registration:QueueUrl</c>, through the message bus.
/// </summary>
public partial class RegistrationBundlePublisher(
    IMessagePublisher messagePublisher,
    IOptions<AwsMessagingOptions> options,
    ILogger<RegistrationBundlePublisher> logger)
    : IRegistrationBundlePublisher
{
    private readonly IMessagePublisher messagePublisher = messagePublisher.ThrowIfNull();
    private readonly AwsSqsOptions queue = options.Value.GetQueue(SqsQueueNames.Registration);

    /// <inheritdoc />
    public async Task PublishAsync(RegistrationBundleMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        // The bus has no route for the message when the queue is not configured, so say why rather than fail on that.
        if (string.IsNullOrWhiteSpace(queue.QueueUrl))
        {
            LogRegistrationBundleQueueIsNotConfigured(message.SubmissionId);
            throw new ServiceUnavailableException(
                "The registration bundle queue is not configured.",
                new InvalidOperationException("AWS:Queues:Registration:QueueUrl is not set."));
        }

        try
        {
            var response = await messagePublisher.PublishAsync(message, cancellationToken);
            LogEnqueuedRegistrationBundle(message.SubmissionId, response.MessageId ?? string.Empty);
        }
        catch (Exception ex) when (ex is AmazonServiceException or AmazonClientException or HttpRequestException
                                       or TimeoutException
                                   || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // SQS being unreachable is retryable for the caller, so it surfaces as 503 rather than 500.
            LogFailedToEnqueueRegistrationBundle(message.SubmissionId, ex);
            throw new ServiceUnavailableException("The registration bundle could not be queued. Try again later.", ex);
        }
    }
}
