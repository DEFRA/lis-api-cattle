// <copyright file="SubmitToCtsHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

using Defra.Livestock.Messaging;
using Microsoft.Extensions.Logging;

/// <summary>
/// Sends each <see cref="SubmitToCts"/> on the CTS queue to CTS. When CTS cannot take it for now, the handler throws
/// and SQS delivers the message again (see <see cref="MessageHandler{TMessage}"/>).
/// </summary>
public sealed class SubmitToCtsHandler(CtsSubmitter submitter, ILogger<SubmitToCtsHandler> logger)
    : MessageHandler<SubmitToCts>(logger)
{
    /// <inheritdoc />
    protected override Task HandleAsync(SubmitToCts message, CancellationToken cancellationToken) =>
        submitter.SubmitAsync(message, cancellationToken);
}
