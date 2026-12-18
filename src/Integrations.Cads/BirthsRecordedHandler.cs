// <copyright file="BirthsRecordedHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cads;

using Defra.Livestock.Messaging;
using Defra.Livestock.Messaging.Contracts;
using Microsoft.Extensions.Logging;

/// <summary>
/// Tells CADS about the births in each <see cref="BirthsRecorded"/> on the CADS notification queue. If CADS does not take
/// them, the handler throws and SQS delivers the notification again (see <see cref="MessageHandler{TMessage}"/>).
/// </summary>
public sealed class BirthsRecordedHandler(ICadsClient cads, ILogger<BirthsRecordedHandler> logger)
    : MessageHandler<BirthsRecorded>(logger)
{
    /// <inheritdoc />
    protected override Task HandleAsync(BirthsRecorded message, CancellationToken cancellationToken) =>
        cads.NotifyBirthsAsync(message, cancellationToken);
}
