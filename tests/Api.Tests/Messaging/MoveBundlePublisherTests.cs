// <copyright file="MoveBundlePublisherTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Messaging;

using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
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

    private readonly Mock<IAmazonSQS> sqs = new();

    [Fact]
    public async Task PublishAsync_SendsTheBundleWithTheCorrelationIdAttribute()
    {
        // Arrange
        SendMessageRequest? sent = null;
        sqs.Setup(s => s.SendMessageAsync(It.IsAny<SendMessageRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SendMessageRequest, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync(new SendMessageResponse { MessageId = "m-1" });
        var message = Message();

        // Act
        await CreatePublisher(QueueUrl).PublishAsync(message, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(sent);
        Assert.Equal(QueueUrl, sent.QueueUrl);
        Assert.Equal("corr-1061", sent.MessageAttributes[MoveBundleMessage.CorrelationIdAttribute].StringValue);
        var body = JsonSerializer.Deserialize<MoveBundleMessage>(sent.MessageBody, MoveBundlePublisher.SerializerOptions);
        Assert.NotNull(body);
        Assert.Equal(message.SubmissionId, body.SubmissionId);
        Assert.Equal("corr-1061", body.CorrelationId);
        Assert.Equal("MOV-1061", body.Bundle.ClientReference);
        Assert.Equal("on", body.Bundle.Direction);
        Assert.Equal(new DateOnly(2026, 11, 1), Assert.Single(body.Bundle.Animals).DateOfMove);
    }

    [Fact]
    public async Task PublishAsync_WhenSqsFails_ThrowsServiceUnavailable()
    {
        // Arrange
        sqs.Setup(s => s.SendMessageAsync(It.IsAny<SendMessageRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonSQSException("Service unavailable"));

        // Act & Assert
        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            CreatePublisher(QueueUrl).PublishAsync(Message(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PublishAsync_WhenSqsCannotBeReached_ThrowsServiceUnavailable()
    {
        // Arrange
        sqs.Setup(s => s.SendMessageAsync(It.IsAny<SendMessageRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Connection refused"));

        // Act & Assert
        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            CreatePublisher(QueueUrl).PublishAsync(Message(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PublishAsync_WhenTheQueueIsNotConfigured_ThrowsServiceUnavailableAndSendsNothing()
    {
        // Arrange
        var publisher = CreatePublisher(string.Empty);

        // Act & Assert
        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            publisher.PublishAsync(Message(), TestContext.Current.CancellationToken));

        // Assert
        sqs.Verify(s => s.SendMessageAsync(It.IsAny<SendMessageRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static MoveBundleMessage Message() => new()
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
            sqs.Object,
            Options.Create(new AwsMessagingOptions { Queues = { [SqsQueueNames.Move] = new() { QueueUrl = queueUrl } } }),
            NullLogger<MoveBundlePublisher>.Instance);
}
