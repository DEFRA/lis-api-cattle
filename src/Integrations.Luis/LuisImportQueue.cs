// <copyright file="LuisImportQueue.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AWS.Messaging.Publishers.SQS;
using Microsoft.Extensions.Options;

/// <summary>
/// Puts messages on the LUIS import FIFO queue through the shared message bus. Every message is in one message group,
/// so they are handled one at a time, in the order they were sent: a tag cancelled on a later page is not cancelled
/// before the page that added it is imported.
/// </summary>
public sealed class LuisImportQueue(ISQSPublisher publisher, IOptions<LuisQueueOptions> options) : ILuisImportQueue
{
    /// <summary>The one message group every message is sent in.</summary>
    public const string MessageGroupId = "luis-export";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <inheritdoc />
    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.QueueUrl);

    /// <summary>
    /// The deduplication ID of a message: a hash of its content, so the same page sent twice within SQS's five minute
    /// window is queued once.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>The deduplication ID.</returns>
    public static string DeduplicationIdOf(ImportLuisTags message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var json = JsonSerializer.Serialize(message, SerializerOptions);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }

    /// <inheritdoc />
    public Task SendAsync(ImportLuisTags message, CancellationToken cancellationToken) =>
        publisher.SendAsync(
            message,
            new SQSOptions { MessageGroupId = MessageGroupId, MessageDeduplicationId = DeduplicationIdOf(message) },
            cancellationToken);
}
