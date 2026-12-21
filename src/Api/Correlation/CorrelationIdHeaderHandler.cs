// <copyright file="CorrelationIdHeaderHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Correlation;

using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Messaging.Correlation;

/// <summary>
/// Adds <c>x-cdp-request-id</c> to an outbound call from <see cref="CorrelationIdContext"/> (Correlation ID standard).
/// The context is set both for an HTTP request (by <see cref="CorrelationIdMiddleware"/>) and for a queue message (by
/// the message handler), so a call made by a worker carries the ID too. ASP.NET's header propagation only works inside
/// an HTTP request and throws in a worker. A call made with no correlation ID in context goes without the header, and
/// a header the caller set is kept.
/// </summary>
public sealed class CorrelationIdHeaderHandler : DelegatingHandler
{
    /// <inheritdoc />
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var correlationId = CorrelationIdContext.Value;
        if (!string.IsNullOrWhiteSpace(correlationId) && !request.Headers.Contains(TraceHeaders.CdpRequestId))
        {
            request.Headers.TryAddWithoutValidation(TraceHeaders.CdpRequestId, correlationId);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
