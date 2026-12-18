// <copyright file="IKrdsClient.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Krds;

using Defra.Livestock.Integrations.Krds.Models;

/// <summary>
/// Calls the keeper-data-api (KRDS) V2 endpoints and returns what KRDS returns. Each call goes through a circuit
/// breaker; an open circuit surfaces as the strategies SDK's circuit-breaker exception.
/// </summary>
public interface IKrdsClient
{
    /// <summary>
    /// Gets a holding by its county, parish and holding number.
    /// </summary>
    /// <param name="county">The two-digit county.</param>
    /// <param name="parish">The three-digit parish.</param>
    /// <param name="holding">The four-digit holding number.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <exception cref="ArgumentException">A CPH segment does not match the expected format, or KRDS rejected the CPH.</exception>
    /// <exception cref="Defra.Livestock.Sdk.Core.Exceptions.NotFoundException">The CPH is not known.</exception>
    /// <returns>The holding.</returns>
    Task<KrdsHolding> GetHoldingAsync(string county, string parish, string holding, CancellationToken cancellationToken = default);

    /// <summary>
    /// Searches holdings.
    /// </summary>
    /// <param name="search">The search, paging and sorting parameters.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <exception cref="ArgumentException">KRDS rejected the search parameters.</exception>
    /// <returns>One page of holdings.</returns>
    Task<KrdsPaginatedResult<KrdsHolding>> SearchHoldingsAsync(KrdsHoldingSearch search, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets a user account and its CPH associations by identity provider subject. The associations are those captured
    /// when the user last signed in; no refresh is performed.
    /// </summary>
    /// <param name="subject">The identity provider subject.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <exception cref="ArgumentException">The subject is blank or was rejected by KRDS.</exception>
    /// <exception cref="Defra.Livestock.Sdk.Core.Exceptions.NotFoundException">The subject is not known.</exception>
    /// <returns>The user account.</returns>
    Task<KrdsUserAccount> GetUserAccountAsync(string subject, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ensures a user account exists for the identity provider claims: KRDS refreshes an existing account (matched by
    /// subject, or by an email with no subject yet) or creates one.
    /// </summary>
    /// <param name="request">The claims. They are checked as KRDS checks them, so a bad request fails without a call.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <exception cref="ArgumentException">A claim is missing or invalid, or was rejected by KRDS.</exception>
    /// <exception cref="Defra.Livestock.Sdk.Core.Exceptions.ConflictException">The email belongs to a different account.</exception>
    /// <exception cref="Defra.Livestock.Sdk.Core.Exceptions.ServiceUnavailableException">KRDS is temporarily unavailable.</exception>
    /// <returns>The user account.</returns>
    Task<KrdsUserAccount> EnsureUserAccountAsync(KrdsEnsureUserAccountRequest request, CancellationToken cancellationToken = default);
}
