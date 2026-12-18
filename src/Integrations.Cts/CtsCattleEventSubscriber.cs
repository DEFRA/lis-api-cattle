// <copyright file="CtsCattleEventSubscriber.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

using Defra.Livestock.Messaging;
using Defra.Livestock.Messaging.Contracts;
using Microsoft.Extensions.Logging;

/// <summary>
/// Takes each cattle event the API publishes and puts it on the CTS queue, so CTS is sent what LIS recorded and its
/// outages only hold up the CTS queue.
/// </summary>
public sealed partial class CtsCattleEventSubscriber(ICtsQueue queue, ILogger<CtsCattleEventSubscriber> logger)
    : ICattleEventSubscriber
{
    /// <inheritdoc />
    public Task OnBirthsRecordedAsync(BirthsRecorded births, CancellationToken cancellationToken) =>
        SubmitAsync(new SubmitToCts { Kind = CtsRequestKinds.Births, Births = births }, cancellationToken);

    /// <inheritdoc />
    public Task OnMovesRecordedAsync(MovesRecorded moves, CancellationToken cancellationToken) =>
        SubmitAsync(new SubmitToCts { Kind = CtsRequestKinds.Moves, Moves = moves }, cancellationToken);

    /// <inheritdoc />
    public Task OnDeathsRecordedAsync(DeathsRecorded deaths, CancellationToken cancellationToken) =>
        SubmitAsync(new SubmitToCts { Kind = CtsRequestKinds.Deaths, Deaths = deaths }, cancellationToken);

    private async Task SubmitAsync(SubmitToCts message, CancellationToken cancellationToken)
    {
        if (!queue.IsConfigured)
        {
            LogNotSent(message.Kind, message.SubmissionId);
            return;
        }

        await queue.SubmitAsync(message, cancellationToken);
        LogQueued(message.Kind, message.SubmissionId);
    }

    [LoggerMessage(LogLevel.Information, "Queued the {Kind} of submission {SubmissionId} for CTS")]
    private partial void LogQueued(string kind, Guid submissionId);

    [LoggerMessage(LogLevel.Warning, "The {Kind} of submission {SubmissionId} were not sent to CTS because CtsQueue:QueueUrl is not set")]
    private partial void LogNotSent(string kind, Guid submissionId);
}
