// <copyright file="MoveBundlePublisherTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Messaging;

using Amazon.SQS;
using AWS.Messaging;
using AWS.Messaging.Publishers;
using AWS.Messaging.Publishers.SQS;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Messaging.Move;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MoveBundlePublisher = Defra.Livestock.Api.Messaging.Move.MoveBundlePublisher;

public class MoveBundlePublisherTests
{
    private const string QueueUrl = "http://localhost:4566/000000000000/lis_cattle_move_bundle";

    private readonly Mock<IMessagePublisher> bus = new();

    [Fact]
    public async Task PublishAsync_PublishesTheBundleOnTheBus()
    {
        // Arrange
        MoveBundleMessage? published = null;
        bus.Setup(b => b.PublishAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MoveBundleMessage, CancellationToken>((m, _) => published = m)
            .ReturnsAsync(new SQSSendResponse { MessageId = "m-1" });
        var message = Message();

        // Act
        await CreatePublisher(QueueUrl).PublishAsync(message, TestContext.Current.CancellationToken);

        // Assert
        Assert.Same(message, published);
    }

    [Fact]
    public async Task PublishAsync_WhenSqsFails_ThrowsServiceUnavailable()
    {
        // Arrange
        bus.Setup(b => b.PublishAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonSQSException("Service unavailable"));

        // Act & Assert
        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            CreatePublisher(QueueUrl).PublishAsync(Message(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PublishAsync_WhenSqsCannotBeReached_ThrowsServiceUnavailable()
    {
        // Arrange
        bus.Setup(b => b.PublishAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Connection refused"));

        // Act & Assert
        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            CreatePublisher(QueueUrl).PublishAsync(Message(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PublishAsync_WhenTheQueueIsNotConfigured_ThrowsServiceUnavailableAndPublishesNothing()
    {
        // Arrange
        var publisher = CreatePublisher(string.Empty);

        // Act & Assert
        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            publisher.PublishAsync(Message(), TestContext.Current.CancellationToken));
        bus.Verify(b => b.PublishAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    internal static MoveBundleMessage Message() => new()
    {
        SubmissionId = Guid.NewGuid(),
        CorrelationId = "corr-1061",
        AcceptedAt = DateTimeOffset.UtcNow,
        Bundle = new MoveBundleRequest
        {
            ClientReference = "MOV-1061",
            Holding = new HoldingRequest { Cph = "10/081/1234" },
            SubmittedBy = "system",
            Direction = "on",
            Animals = [new AnimalMoveRequest { EarTag = "UK 12 3456 100003", DateOfMove = new DateOnly(2026, 11, 1) }],
        },
    };

    private MoveBundlePublisher CreatePublisher(string queueUrl) =>
        new(
            bus.Object,
            Options.Create(new AwsMessagingOptions { Queues = { [SqsQueueNames.Move] = new() { QueueUrl = queueUrl } } }),
            NullLogger<MoveBundlePublisher>.Instance);
}
