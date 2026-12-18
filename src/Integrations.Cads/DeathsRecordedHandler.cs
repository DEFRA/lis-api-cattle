// <copyright file="DeathsRecordedHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cads;

using Defra.Livestock.Messaging;
using Defra.Livestock.Messaging.Contracts;
using Microsoft.Extensions.Logging;

/// <summary>
/// Tells CADS about the deaths in each <see cref="DeathsRecorded"/> on the CADS notification queue. If CADS does not take
/// them, the handler throws and SQS delivers the notification again (see <see cref="MessageHandler{TMessage}"/>).
/// </summary>
public sealed class DeathsRecordedHandler(ICadsClient cads, ILogger<DeathsRecordedHandler> logger)
    : MessageHandler<DeathsRecorded>(logger)
{
    /// <inheritdoc />
    protected override Task HandleAsync(DeathsRecorded message, CancellationToken cancellationToken) =>
        cads.NotifyDeathsAsync(message, cancellationToken);
}
