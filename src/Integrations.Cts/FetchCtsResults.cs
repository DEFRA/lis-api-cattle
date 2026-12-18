// <copyright file="FetchCtsResults.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

/// <summary>
/// A message on the CTS queue, sent with a delay: ask CTS for the validation results of a request it has a receipt
/// for. While the results are not all in, the handler sends another, so a request is polled until it completes.
/// </summary>
public sealed record FetchCtsResults
{
    /// <summary>The message type identifier on the bus.</summary>
    public const string MessageType = "defra.livestock.cattle.cts.fetch-results.v1";

    /// <summary>Gets the request (<c>cts.requests.id</c>).</summary>
    public required Guid RequestId { get; init; }

    /// <summary>Gets the LIS submission the request reports, for the logs.</summary>
    public required Guid SubmissionId { get; init; }
}
