// <copyright file="CadsClient.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cads;

using System.Globalization;
using Defra.Livestock.Messaging.Contracts;
using Defra.Livestock.Messaging.Correlation;
using Defra.Livestock.Sdk.Strategies.Operations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Posts births, deaths and moves to CADS through the strategies SDK: a REST strategy inside a circuit breaker. The
/// payload is the event as LIS published it until the CADS contract is agreed.
/// </summary>
public sealed partial class CadsClient(
    IRestStrategyFactory<CadsClient> restStrategyFactory,
    ICircuitBreakerStrategyFactory<CadsClient> circuitBreakerStrategyFactory,
    IOptions<CadsApiOptions> options,
    ILogger<CadsClient> logger)
    : ICadsClient
{
    /// <summary>The header carrying the submission ID, so CADS can ignore a notification it already has.</summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    /// <inheritdoc />
    public Task NotifyBirthsAsync(BirthsRecorded births, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(births);
        return PostAsync("Notify births", "notify-births-to-cads", options.Value.BirthsResource, births.SubmissionId, births.Births.Count, births, cancellationToken);
    }

    /// <inheritdoc />
    public Task NotifyMovesAsync(MovesRecorded moves, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(moves);
        return PostAsync("Notify moves", "notify-moves-to-cads", options.Value.MovesResource, moves.SubmissionId, moves.Moves.Count, moves, cancellationToken);
    }

    /// <inheritdoc />
    public Task NotifyDeathsAsync(DeathsRecorded deaths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deaths);
        return PostAsync("Notify deaths", "notify-deaths-to-cads", options.Value.DeathsResource, deaths.SubmissionId, deaths.Deaths.Count, deaths, cancellationToken);
    }

    private async Task PostAsync<TPayload>(
        string action,
        string circuitKey,
        string resource,
        Guid submissionId,
        int count,
        TPayload payload,
        CancellationToken cancellationToken)
    {
        await circuitBreakerStrategyFactory
            .BuildCircuitBreakerStrategy()
            .WithCircuitKey(circuitKey)
            .WithCancellationToken(cancellationToken)
            .WithAction(async ct =>
            {
                var request = restStrategyFactory
                    .BuildRestStrategy()
                    .WithCancellationToken(ct)
                    .WithTimeout(options.Value.NotifyTimeout)
                    .WithActionDescription(action)
                    .WithResourceUrl(resource)
                    .WithPost()
                    .WithHeader(IdempotencyKeyHeader, submissionId.ToString("D", CultureInfo.InvariantCulture));

                // Notifications are sent from the queue worker, outside any request, so the correlation ID the message
                // bus restored is added here rather than by header propagation.
                if (!string.IsNullOrWhiteSpace(CorrelationIdContext.Value))
                {
                    request = request.WithHeader(CorrelationIdContext.HeaderName, CorrelationIdContext.Value);
                }

                await request.WithPayload(payload).ExecuteWithoutResponse();
                return true;
            })
            .Execute<bool>();

        LogNotifiedCads(action, submissionId, count);
    }

    [LoggerMessage(LogLevel.Information, "{Action}: told CADS about {Count} animals from submission {SubmissionId}")]
    private partial void LogNotifiedCads(string action, Guid submissionId, int count);
}
