// <copyright file="RegistrationBundleMessageHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Registration;

using Defra.Livestock.Api.Extensions;
using Defra.Livestock.Messaging;
using Microsoft.Extensions.Logging;

/// <summary>
/// Takes registration bundles off the SQS queue and passes each to <see cref="IRegistrationBundleHandler"/>. The
/// message is deleted once the handler has stored the bundle's CTS outcome; if the handler throws, SQS delivers it
/// again (see <see cref="MessageHandler{TMessage}"/>).
/// </summary>
public sealed partial class RegistrationBundleMessageHandler(
    IRegistrationBundleHandler handler,
    ILogger<RegistrationBundleMessageHandler> logger)
    : MessageHandler<RegistrationBundleMessage>(logger)
{
    private readonly IRegistrationBundleHandler handler = handler.ThrowIfNull();
    private readonly ILogger<RegistrationBundleMessageHandler> logger = logger;

    /// <inheritdoc />
    protected override async Task HandleAsync(RegistrationBundleMessage message, CancellationToken cancellationToken)
    {
        // A message without a bundle never succeeds, so it is left to go to the dead-letter queue.
        if (message.SubmissionId == Guid.Empty || message.Bundle is null)
        {
            throw new InvalidOperationException("The registration bundle message has no submission ID or no bundle.");
        }

        var outcome = await handler.HandleAsync(message, cancellationToken);
        LogRegistrationBundleProcessed(message.SubmissionId, outcome);
    }

    /// <inheritdoc />
    protected override string? CorrelationIdOf(RegistrationBundleMessage message) => message.CorrelationId;

    [LoggerMessage(LogLevel.Information, "Registration bundle {SubmissionId} processed: {Outcome}")]
    private partial void LogRegistrationBundleProcessed(Guid submissionId, RegistrationBundleOutcome outcome);
}
