// <copyright file="MovesRecordedHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cads;

using Defra.Livestock.Messaging;
using Defra.Livestock.Messaging.Contracts;
using Microsoft.Extensions.Logging;

/// <summary>
/// Tells CADS about the moves in each <see cref="MovesRecorded"/> on the CADS notification queue. If CADS does not take
/// them, the handler throws and SQS delivers the notification again (see <see cref="MessageHandler{TMessage}"/>).
/// </summary>
public sealed class MovesRecordedHandler(ICadsClient cads, ILogger<MovesRecordedHandler> logger)
    : MessageHandler<MovesRecorded>(logger)
{
    /// <inheritdoc />
    protected override Task HandleAsync(MovesRecorded message, CancellationToken cancellationToken) =>
        cads.NotifyMovesAsync(message, cancellationToken);
}
