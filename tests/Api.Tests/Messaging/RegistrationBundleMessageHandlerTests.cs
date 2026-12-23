// <copyright file="RegistrationBundleMessageHandlerTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Messaging;

using System.Text.Json;
using AWS.Messaging;
using Defra.Livestock.Api.Messaging.Events;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Messaging.Correlation;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

public class RegistrationBundleMessageHandlerTests
{
    private readonly Mock<IRegistrationBundleHandler> inner = new();
    private readonly Mock<ICattleEventPublisher> events = new();

    [Fact]
    public async Task HandleAsync_PassesTheBundleOnWithTheEnvelopeCorrelationId()
    {
        // Arrange
        string? seenCorrelationId = null;
        inner.Setup(h => h.HandleAsync(It.IsAny<RegistrationBundleMessage>(), It.IsAny<CancellationToken>()))
            .Callback(() => seenCorrelationId = CorrelationIdContext.Value)
            .ReturnsAsync(RegistrationBundleOutcome.Stored);
        var envelope = Envelope(RegistrationBundleHandlerTests.Message(), correlationId: "corr-from-envelope");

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
        inner.Setup(h => h.HandleAsync(It.IsAny<RegistrationBundleMessage>(), It.IsAny<CancellationToken>()))
            .Callback(() => seenCorrelationId = CorrelationIdContext.Value)
            .ReturnsAsync(RegistrationBundleOutcome.Stored);

        // Act
        await CreateHandler().HandleAsync(Envelope(RegistrationBundleHandlerTests.Message()), TestContext.Current.CancellationToken);

        // Assert
        seenCorrelationId.ShouldBe("corr-925");
    }

    [Fact]
    public async Task HandleAsync_WhenTheHandlerThrows_FailsSoSqsDeliversItAgain()
    {
        // Arrange
        inner.Setup(h => h.HandleAsync(It.IsAny<RegistrationBundleMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("CTS is down"));

        // Act
        var status = await CreateHandler().HandleAsync(Envelope(RegistrationBundleHandlerTests.Message()), TestContext.Current.CancellationToken);

        // Assert
        status.IsFailed.ShouldBeTrue();
        CorrelationIdContext.Value.ShouldBeNull();
    }

    [Fact]
    public async Task HandleAsync_WhenTheMessageHasNoBundle_FailsWithoutCallingTheHandler()
    {
        // Arrange
        var message = RegistrationBundleHandlerTests.Message();
        message.Bundle = null!;

        // Act
        var status = await CreateHandler().HandleAsync(Envelope(message), TestContext.Current.CancellationToken);

        // Assert
        status.IsFailed.ShouldBeTrue();
        inner.Verify(h => h.HandleAsync(It.IsAny<RegistrationBundleMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_PublishesTheEventsTheBundleRecorded_AfterHandlingIt()
    {
        // Arrange
        var handled = false;
        inner.Setup(h => h.HandleAsync(It.IsAny<RegistrationBundleMessage>(), It.IsAny<CancellationToken>()))
            .Callback(() => handled = true)
            .ReturnsAsync(RegistrationBundleOutcome.Stored);
        events.Setup(e => e.PublishBirthsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback(() => handled.ShouldBeTrue())
            .Returns(Task.CompletedTask);
        var message = RegistrationBundleHandlerTests.Message();

        // Act
        var status = await CreateHandler().HandleAsync(Envelope(message), TestContext.Current.CancellationToken);

        // Assert
        status.IsSuccess.ShouldBeTrue();
        events.Verify(e => e.PublishBirthsAsync(message.SubmissionId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_WhenTheEventsCannotBePublished_FailsSoSqsDeliversItAgain()
    {
        // Arrange
        inner.Setup(h => h.HandleAsync(It.IsAny<RegistrationBundleMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RegistrationBundleOutcome.Stored);
        events.Setup(e => e.PublishBirthsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("SNS is down"));

        // Act
        var status = await CreateHandler().HandleAsync(Envelope(RegistrationBundleHandlerTests.Message()), TestContext.Current.CancellationToken);

        // Assert
        status.IsFailed.ShouldBeTrue();
    }

    private static MessageEnvelope<RegistrationBundleMessage> Envelope(RegistrationBundleMessage message, string? correlationId = null)
    {
        var envelope = new MessageEnvelope<RegistrationBundleMessage>
        {
            Id = Guid.NewGuid().ToString(),
            MessageTypeIdentifier = RegistrationBundleMessage.MessageType,
            Message = message,
        };
        if (correlationId != null)
        {
            envelope.Metadata[CorrelationIdSerializationCallback.MetadataKey] = JsonSerializer.SerializeToElement(correlationId);
        }

        return envelope;
    }

    private RegistrationBundleMessageHandler CreateHandler() =>
        new(inner.Object, events.Object, NullLogger<RegistrationBundleMessageHandler>.Instance);
}
