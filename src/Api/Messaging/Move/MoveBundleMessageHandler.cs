// <copyright file="MoveBundleMessageHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

using Defra.Livestock.Api.Extensions;
using Defra.Livestock.Messaging;
using Microsoft.Extensions.Logging;

/// <summary>
/// Takes move bundles off the SQS queue and passes each to <see cref="IMoveBundleHandler"/>. The message is deleted
/// once the handler has a CTS outcome; if the handler throws, SQS delivers it again (see <see cref="MessageHandler{TMessage}"/>).
/// </summary>
public sealed partial class MoveBundleMessageHandler(
    IMoveBundleHandler handler,
    ILogger<MoveBundleMessageHandler> logger)
    : MessageHandler<MoveBundleMessage>(logger)
{
    private readonly IMoveBundleHandler handler = handler.ThrowIfNull();
    private readonly ILogger<MoveBundleMessageHandler> logger = logger;

    /// <inheritdoc />
    protected override async Task HandleAsync(MoveBundleMessage message, CancellationToken cancellationToken)
    {
        // A message without a bundle never succeeds, so it is left to go to the dead-letter queue.
        if (message.SubmissionId == Guid.Empty || message.Bundle is null)
        {
            throw new InvalidOperationException("The move bundle message has no submission ID or no bundle.");
        }

        var outcome = await handler.HandleAsync(message, cancellationToken);
        LogMoveBundleProcessed(message.SubmissionId, outcome);
    }

    /// <inheritdoc />
    protected override string? CorrelationIdOf(MoveBundleMessage message) => message.CorrelationId;

    [LoggerMessage(LogLevel.Information, "Move bundle {SubmissionId} processed: {Outcome}")]
    private partial void LogMoveBundleProcessed(Guid submissionId, MoveBundleOutcome outcome);
}
