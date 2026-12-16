// <copyright file="RegistrationBundleMessageHandlerTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Messaging;

using System.Text.Json;
using AWS.Messaging;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Messaging.Correlation;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

public class RegistrationBundleMessageHandlerTests
{
    private readonly Mock<IRegistrationBundleHandler> inner = new();

    [Fact]
    public async Task HandleAsync_PassesTheBundleOnWithTheEnvelopeCorrelationId()
    {
        // Arrange
        string? seenCorrelationId = null;
        inner.Setup(h => h.HandleAsync(It.IsAny<RegistrationBundleMessage>(), It.IsAny<CancellationToken>()))
            .Callback(() => seenCorrelationId = CorrelationIdContext.Value)
            .ReturnsAsync(RegistrationBundleOutcome.Sent);
        var envelope = Envelope(RegistrationBundleHandlerTests.Message(), correlationId: "corr-from-envelope");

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
        inner.Setup(h => h.HandleAsync(It.IsAny<RegistrationBundleMessage>(), It.IsAny<CancellationToken>()))
            .Callback(() => seenCorrelationId = CorrelationIdContext.Value)
            .ReturnsAsync(RegistrationBundleOutcome.Sent);

        // Act
        await CreateHandler().HandleAsync(Envelope(RegistrationBundleHandlerTests.Message()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("corr-925", seenCorrelationId);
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
        Assert.True(status.IsFailed);
        Assert.Null(CorrelationIdContext.Value);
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
        Assert.True(status.IsFailed);
        inner.Verify(h => h.HandleAsync(It.IsAny<RegistrationBundleMessage>(), It.IsAny<CancellationToken>()), Times.Never);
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
        new(inner.Object, NullLogger<RegistrationBundleMessageHandler>.Instance);
}
