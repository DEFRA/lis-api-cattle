// <copyright file="CorrelationIdSerializationCallback.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Messaging.Correlation;

using System.Text.Json;
using AWS.Messaging;
using AWS.Messaging.Serialization;

/// <summary>
/// Writes the current correlation ID onto every outgoing message envelope, as the CloudEvents extension attribute
/// <see cref="MetadataKey"/>, so the handler can carry on the request that sent it.
/// </summary>
internal sealed class CorrelationIdSerializationCallback : ISerializationCallback
{
    /// <summary>The envelope attribute that holds the correlation ID. CloudEvents names are lower-case letters and digits.</summary>
    public const string MetadataKey = "correlationid";

    /// <inheritdoc />
    public ValueTask PreSerializationAsync(MessageEnvelope messageEnvelope)
    {
        ArgumentNullException.ThrowIfNull(messageEnvelope);

        var correlationId = CorrelationIdContext.Value;
        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            messageEnvelope.Metadata[MetadataKey] = JsonSerializer.SerializeToElement(correlationId);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<string> PostSerializationAsync(string message) => ValueTask.FromResult(message);

    /// <inheritdoc />
    public ValueTask<string> PreDeserializationAsync(string message) => ValueTask.FromResult(message);

    /// <inheritdoc />
    public ValueTask PostDeserializationAsync(MessageEnvelope messageEnvelope) => ValueTask.CompletedTask;
}
