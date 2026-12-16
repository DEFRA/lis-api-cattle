// <copyright file="IHealthService.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Interfaces;

using Defra.Livestock.Api.Models;

public interface IHealthService
{
    Task<HealthCheckResponse> CheckHealthAsync(CancellationToken cancellationToken = default);

    Task<ComponentHealthResult> CheckDatabaseHealthAsync(CancellationToken cancellationToken = default);

    Task<ComponentHealthResult> CheckQueueHealthAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, ComponentHealthResult>> CheckBundleQueuesHealthAsync(CancellationToken cancellationToken = default);

    Task<ComponentHealthResult> CheckQuartzHealthAsync(CancellationToken cancellationToken = default);
}
