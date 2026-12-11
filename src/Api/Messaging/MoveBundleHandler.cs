// <copyright file="MoveBundleHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Lis.Api.Messaging;

using Defra.Lis.Api.Cts;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.Extensions.Logging;

/// <summary>
/// Sends a queued move bundle to CTS as one Movement request (LREG-1061). Nothing is stored: the CTS receipt, or
/// the error, is logged with the submission and correlation IDs.
/// </summary>
/// <remarks>
/// The CTS transaction ID is the submission ID, so a redelivered message is answered by CTS as already submitted
/// (CTWS807) rather than registering the moves twice. A transient CTS failure (after the client's own retries) is
/// thrown, so the message stays on the queue and is tried again, and goes to the dead-letter queue after the
/// queue's maxReceiveCount. Any other CTS error is final and is logged.
/// </remarks>
public partial class MoveBundleHandler(
    ICtsWebClient ctsWebClient,
    TimeProvider timeProvider,
    ILogger<MoveBundleHandler> logger)
    : IMoveBundleHandler
{
    private readonly ICtsWebClient ctsWebClient = ctsWebClient.ThrowIfNull();
    private readonly TimeProvider timeProvider = timeProvider.ThrowIfNull();

    /// <inheritdoc />
    public async Task<MoveBundleOutcome> HandleAsync(MoveBundleMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(message.Bundle);

        var payload = CtsMovementRequestBuilder.Build(message.SubmissionId, message.Bundle, timeProvider.GetUtcNow());
        var result = await ctsWebClient.SubmitAsync(CtsMovementRequestBuilder.Operation, payload, cancellationToken);

        if (result.IsAccepted)
        {
            LogMoveBundleSentToCts(message.SubmissionId, message.Bundle.ClientReference, result.ReceiptNumber!.Value, message.Bundle.Animals.Count);
            return MoveBundleOutcome.Sent;
        }

        if (result.ErrorCode == CtsSubmitResult.AlreadySubmittedExNum)
        {
            // An earlier delivery was sent, but its message was not deleted. That delivery logged the receipt.
            LogMoveBundleAlreadySubmitted(message.SubmissionId, CtsMovementRequestBuilder.TxnIdFor(message.SubmissionId));
            return MoveBundleOutcome.AlreadySubmitted;
        }

        if (result.IsTransient)
        {
            throw new ServiceUnavailableException(
                $"CTS could not take move bundle {message.SubmissionId} ({result.ErrorCode}: {result.ErrorText}).",
                new InvalidOperationException(result.ErrorText ?? result.ErrorCode));
        }

        LogMoveBundleRejectedByCts(message.SubmissionId, message.Bundle.ClientReference, result.ErrorCode, result.ErrorText);
        return MoveBundleOutcome.Rejected;
    }
}
