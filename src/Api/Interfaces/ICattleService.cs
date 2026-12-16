// <copyright file="ICattleService.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Interfaces;

using Defra.Livestock.Api.Models;
using Defra.Livestock.Api.Models.Responses;

public interface ICattleService
{
    Task<IEnumerable<CattleResponse>> GetCattleForHoldingAsync(string cph, CattleFilter? filter = null, CancellationToken cancellationToken = default);

    Task<CattleDetailsResponse> GetCattleDetailsAsync(string earTag, CancellationToken cancellationToken = default);

    Task<IEnumerable<BundleResponse>> GetBundlesForHoldingAsync(string cph);
}
