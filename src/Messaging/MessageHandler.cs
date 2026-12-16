// <copyright file="MessageHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging;

using System.Text.Json;
using AWS.Messaging;
using Defra.Livestock.Messaging.Correlation;
using Microsoft.Extensions.Logging;

/// <summary>
/// The base for every message handler in the cattle services, so each one retries the same way.
/// </summary>
/// <remarks>
/// <para>
/// The handler runs with the correlation ID of the request that sent the message. When it returns, the message is
/// deleted. When it throws, the message is left on the queue: SQS delivers it again after the visibility timeout, and
/// moves it to the dead-letter queue after the queue's maxReceiveCount. So throw for a failure that may clear up
/// (a timeout, a 5xx, an open circuit), and record and return for one that never will (bad data, a 4xx).
/// </para>
/// <para>
/// A message that cannot be read never reaches the handler: AWS.Messaging leaves it on the queue, so it also ends up
/// on the dead-letter queue.
/// </para>
/// </remarks>
/// <typeparam name="TMessage">The message type.</typeparam>
public abstract partial class MessageHandler<TMessage>(ILogger logger) : IMessageHandler<TMessage>
    where TMessage : class
{
    private readonly ILogger logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public async Task<MessageProcessStatus> HandleAsync(MessageEnvelope<TMessage> messageEnvelope, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(messageEnvelope);

        var correlationId = CorrelationIdOf(messageEnvelope);
        CorrelationIdContext.Value = correlationId;
        using var scope = logger.BeginScope(new Dictionary<string, object?>
        {
            ["CorrelationId"] = correlationId,
            ["MessageId"] = messageEnvelope.Id,
            ["MessageType"] = messageEnvelope.MessageTypeIdentifier,
        });

        try
        {
            await HandleAsync(messageEnvelope.Message, token);
            return MessageProcessStatus.Success();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Shutting down: the message becomes visible again after the visibility timeout.
            return MessageProcessStatus.Failed();
        }
        catch (Exception ex)
        {
            LogMessageWillBeRetried(messageEnvelope.MessageTypeIdentifier, messageEnvelope.Id, ex);
            return MessageProcessStatus.Failed();
        }
        finally
        {
            CorrelationIdContext.Value = null;
        }
    }

    /// <summary>
    /// Handles one message. Throw to have SQS deliver it again.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="cancellationToken">Cancelled when the service stops.</param>
    /// <returns>A task that completes when the message has been handled.</returns>
    protected abstract Task HandleAsync(TMessage message, CancellationToken cancellationToken);

    /// <summary>
    /// The correlation ID to fall back on when the envelope has none, such as one carried in the message body.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>The correlation ID, or <see langword="null"/>.</returns>
    protected virtual string? CorrelationIdOf(TMessage message) => null;

    private string? CorrelationIdOf(MessageEnvelope<TMessage> envelope)
    {
        if (envelope.Metadata.TryGetValue(CorrelationIdSerializationCallback.MetadataKey, out var value)
            && value.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(value.GetString()))
        {
            return value.GetString();
        }

        return envelope.Message is { } message ? CorrelationIdOf(message) : null;
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Message {MessageType} {MessageId} failed. SQS will deliver it again, and moves it to the dead-letter queue after the queue's maxReceiveCount")]
    private partial void LogMessageWillBeRetried(string messageType, string messageId, Exception exception);
}
