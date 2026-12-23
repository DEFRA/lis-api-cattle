// <copyright file="MoveBundleMessageHandlerTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Messaging;

using System.Text.Json;
using AWS.Messaging;
using Defra.Livestock.Api.Messaging.Events;
using Defra.Livestock.Api.Messaging.Move;
using Defra.Livestock.Messaging.Correlation;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

public class MoveBundleMessageHandlerTests
{
    private readonly Mock<IMoveBundleHandler> inner = new();
    private readonly Mock<ICattleEventPublisher> events = new();

    [Fact]
    public async Task HandleAsync_PassesTheBundleOnWithTheEnvelopeCorrelationId()
    {
        // Arrange
        string? seenCorrelationId = null;
        inner.Setup(h => h.HandleAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()))
            .Callback(() => seenCorrelationId = CorrelationIdContext.Value)
            .ReturnsAsync(MoveBundleOutcome.Applied);
        var envelope = Envelope(MoveBundlePublisherTests.Message(), correlationId: "corr-from-envelope");

        // Act
        var status = await CreateHandler().HandleAsync(envelope, TestContext.Current.CancellationToken);

        // Assert
        status.IsSuccess.ShouldBeTrue();
        seenCorrelationId.ShouldBe("corr-from-envelope");
        CorrelationIdContext.Value.ShouldBeNull();
    }

    [Fact]
    public async Task HandleAsync_WithoutAnEnvelopeCorrelationId_UsesTheOneInTheMessage()
    {
        // Arrange
        string? seenCorrelationId = null;
        inner.Setup(h => h.HandleAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()))
            .Callback(() => seenCorrelationId = CorrelationIdContext.Value)
            .ReturnsAsync(MoveBundleOutcome.Applied);

        // Act
        await CreateHandler().HandleAsync(Envelope(MoveBundlePublisherTests.Message()), TestContext.Current.CancellationToken);

        // Assert
        seenCorrelationId.ShouldBe("corr-1061");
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
        status.IsFailed.ShouldBeTrue();
        CorrelationIdContext.Value.ShouldBeNull();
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
        status.IsFailed.ShouldBeTrue();
        inner.Verify(h => h.HandleAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_PublishesTheEventsTheBundleRecorded_AfterHandlingIt()
    {
        // Arrange
        var handled = false;
        inner.Setup(h => h.HandleAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()))
            .Callback(() => handled = true)
            .ReturnsAsync(MoveBundleOutcome.Applied);
        events.Setup(e => e.PublishMovementsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback(() => handled.ShouldBeTrue())
            .Returns(Task.CompletedTask);
        var message = MoveBundlePublisherTests.Message();

        // Act
        var status = await CreateHandler().HandleAsync(Envelope(message), TestContext.Current.CancellationToken);

        // Assert
        status.IsSuccess.ShouldBeTrue();
        events.Verify(e => e.PublishMovementsAsync(message.SubmissionId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_WhenTheEventsCannotBePublished_FailsSoSqsDeliversItAgain()
    {
        // Arrange
        inner.Setup(h => h.HandleAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MoveBundleOutcome.Applied);
        events.Setup(e => e.PublishMovementsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("SNS is down"));

        // Act
        var status = await CreateHandler().HandleAsync(Envelope(MoveBundlePublisherTests.Message()), TestContext.Current.CancellationToken);

        // Assert
        status.IsFailed.ShouldBeTrue();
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
        new(inner.Object, events.Object, NullLogger<MoveBundleMessageHandler>.Instance);
}
