// <copyright file="MoveBundleMessageHandlerTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Messaging;

using System.Text.Json;
using AWS.Messaging;
using Defra.Livestock.Api.Messaging.Move;
using Defra.Livestock.Messaging.Correlation;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

public class MoveBundleMessageHandlerTests
{
    private readonly Mock<IMoveBundleHandler> inner = new();

    [Fact]
    public async Task HandleAsync_PassesTheBundleOnWithTheEnvelopeCorrelationId()
    {
        // Arrange
        string? seenCorrelationId = null;
        inner.Setup(h => h.HandleAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()))
            .Callback(() => seenCorrelationId = CorrelationIdContext.Value)
            .ReturnsAsync(MoveBundleOutcome.Sent);
        var envelope = Envelope(MoveBundlePublisherTests.Message(), correlationId: "corr-from-envelope");

        // Act
        var status = await CreateHandler().HandleAsync(envelope, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(status.IsSuccess);
        Assert.Equal("corr-from-envelope", seenCorrelationId);
        Assert.Null(CorrelationIdContext.Value);
    }

    [Fact]
    public async Task HandleAsync_WithoutAnEnvelopeCorrelationId_UsesTheOneInTheMessage()
    {
        // Arrange
        string? seenCorrelationId = null;
        inner.Setup(h => h.HandleAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()))
            .Callback(() => seenCorrelationId = CorrelationIdContext.Value)
            .ReturnsAsync(MoveBundleOutcome.Sent);

        // Act
        await CreateHandler().HandleAsync(Envelope(MoveBundlePublisherTests.Message()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("corr-1061", seenCorrelationId);
    }

    [Fact]
    public async Task HandleAsync_WhenTheHandlerThrows_FailsSoSqsDeliversItAgain()
    {
        // Arrange
        inner.Setup(h => h.HandleAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("CTS is down"));

        // Act
        var status = await CreateHandler().HandleAsync(Envelope(MoveBundlePublisherTests.Message()), TestContext.Current.CancellationToken);

        // Assert
        Assert.True(status.IsFailed);
        Assert.Null(CorrelationIdContext.Value);
    }

    [Fact]
    public async Task HandleAsync_WhenTheMessageHasNoBundle_FailsWithoutCallingTheHandler()
    {
        // Arrange
        var message = MoveBundlePublisherTests.Message();
        message.Bundle = null!;

        // Act
        var status = await CreateHandler().HandleAsync(Envelope(message), TestContext.Current.CancellationToken);

        // Assert
        Assert.True(status.IsFailed);
        inner.Verify(h => h.HandleAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static MessageEnvelope<MoveBundleMessage> Envelope(MoveBundleMessage message, string? correlationId = null)
    {
        var envelope = new MessageEnvelope<MoveBundleMessage>
        {
            Id = Guid.NewGuid().ToString(),
            MessageTypeIdentifier = MoveBundleMessage.MessageType,
            Message = message,
        };
        if (correlationId != null)
        {
            envelope.Metadata[CorrelationIdSerializationCallback.MetadataKey] = JsonSerializer.SerializeToElement(correlationId);
        }

        return envelope;
    }

    private MoveBundleMessageHandler CreateHandler() =>
        new(inner.Object, NullLogger<MoveBundleMessageHandler>.Instance);
}
