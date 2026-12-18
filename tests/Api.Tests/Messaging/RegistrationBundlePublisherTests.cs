// <copyright file="RegistrationBundlePublisherTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Messaging;

using Amazon.SQS;
using AWS.Messaging;
using AWS.Messaging.Publishers;
using AWS.Messaging.Publishers.SQS;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using RegistrationBundlePublisher = Defra.Livestock.Api.Messaging.Registration.RegistrationBundlePublisher;

public class RegistrationBundlePublisherTests
{
    private const string QueueUrl = "http://localhost:4566/000000000000/lis_cattle_registration_bundle";

    private readonly Mock<IMessagePublisher> bus = new();

    [Fact]
    public async Task PublishAsync_PublishesTheBundleOnTheBus()
    {
        // Arrange
        RegistrationBundleMessage? published = null;
        bus.Setup(b => b.PublishAsync(It.IsAny<RegistrationBundleMessage>(), It.IsAny<CancellationToken>()))
            .Callback<RegistrationBundleMessage, CancellationToken>((m, _) => published = m)
            .ReturnsAsync(new SQSSendResponse { MessageId = "m-1" });
        var message = RegistrationBundleHandlerTests.Message();

        // Act
        await CreatePublisher(QueueUrl).PublishAsync(message, TestContext.Current.CancellationToken);

        // Assert
        Assert.Same(message, published);
    }

    [Fact]
    public async Task PublishAsync_WhenSqsFails_ThrowsServiceUnavailable()
    {
        // Arrange
        bus.Setup(b => b.PublishAsync(It.IsAny<RegistrationBundleMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonSQSException("Service unavailable"));

        // Act & Assert
        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            CreatePublisher(QueueUrl).PublishAsync(RegistrationBundleHandlerTests.Message(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PublishAsync_WhenSqsCannotBeReached_ThrowsServiceUnavailable()
    {
        // Arrange
        bus.Setup(b => b.PublishAsync(It.IsAny<RegistrationBundleMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Connection refused"));

        // Act & Assert
        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            CreatePublisher(QueueUrl).PublishAsync(RegistrationBundleHandlerTests.Message(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PublishAsync_WhenTheQueueIsNotConfigured_ThrowsServiceUnavailableAndPublishesNothing()
    {
        // Arrange
        var publisher = CreatePublisher(string.Empty);

        // Act & Assert
        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            publisher.PublishAsync(RegistrationBundleHandlerTests.Message(), TestContext.Current.CancellationToken));
        bus.Verify(b => b.PublishAsync(It.IsAny<RegistrationBundleMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private RegistrationBundlePublisher CreatePublisher(string queueUrl) =>
        new(
            bus.Object,
            Options.Create(new AwsMessagingOptions { Queues = { [SqsQueueNames.Registration] = new() { QueueUrl = queueUrl } } }),
            NullLogger<RegistrationBundlePublisher>.Instance);
}
