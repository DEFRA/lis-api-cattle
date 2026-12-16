// <copyright file="FetchCtsResultsHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

using Defra.Livestock.Messaging;
using Microsoft.Extensions.Logging;

/// <summary>
/// Fetches the CTS results each <see cref="FetchCtsResults"/> on the CTS queue asks for.
/// </summary>
public sealed class FetchCtsResultsHandler(CtsResultsFetcher fetcher, ILogger<FetchCtsResultsHandler> logger)
    : MessageHandler<FetchCtsResults>(logger)
{
    /// <inheritdoc />
    protected override Task HandleAsync(FetchCtsResults message, CancellationToken cancellationToken) =>
        fetcher.FetchAsync(message, cancellationToken);
}
