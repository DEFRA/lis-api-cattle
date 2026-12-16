// <copyright file="KrdsClient.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Krds;

using System.Globalization;
using System.Text.RegularExpressions;
using Defra.Livestock.Integrations.Krds.Models;
using Defra.Livestock.Sdk.Core.Exceptions;
using Defra.Livestock.Sdk.Strategies.Exceptions;
using Defra.Livestock.Sdk.Strategies.Operations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Calls the keeper-data-api (KRDS) V2 endpoints through the strategies SDK: a REST strategy inside a circuit breaker.
/// KRDS error responses are turned into the exceptions the callers map to HTTP statuses.
/// </summary>
public sealed partial class KrdsClient(
    IRestStrategyFactory<KrdsClient> restStrategyFactory,
    ICircuitBreakerStrategyFactory<KrdsClient> circuitBreakerStrategyFactory,
    IOptions<KrdsApiOptions> options,
    ILogger<KrdsClient> logger)
    : IKrdsClient
{
    private const int MaxClaimLength = 256;
    private const int MaxEmailLength = 320;

    /// <inheritdoc />
    public async Task<KrdsHolding> GetHoldingAsync(
        string county,
        string parish,
        string holding,
        CancellationToken cancellationToken = default)
    {
        ValidateSegment(county, CountySegment(), nameof(county), "2 digits");
        ValidateSegment(parish, ParishSegment(), nameof(parish), "3 digits");
        ValidateSegment(holding, HoldingSegment(), nameof(holding), "4 digits");

        var cph = $"{county}/{parish}/{holding}";

        try
        {
            return await circuitBreakerStrategyFactory
                .BuildCircuitBreakerStrategy()
                .WithCircuitKey("get-holding-from-krds")
                .WithCancellationToken(cancellationToken)
                .WithAction(async ct =>
                {
                    var response = await restStrategyFactory
                        .BuildRestStrategy()
                        .WithCancellationToken(ct)
                        .WithTimeout(options.Value.GetHoldingDetailsTimeout)
                        .WithActionDescription("Get holding details")
                        .WithResourceUrl($"api/v2/holdings/{county}/{parish}/{holding}")
                        .WithGet()
                        .ExecuteAndTransform<KrdsHolding, KrdsHolding>(krdsHolding => krdsHolding);

                    LogRetrievedHoldingDetails(cph);

                    return response;
                })
                .Execute<KrdsHolding>();
        }
        catch (RestResponseException ex) when (ex.IsNotFound())
        {
            LogHoldingNotKnownToKrds(cph);

            throw new NotFoundException($"Holding '{cph}' was not found.");
        }
        catch (RestResponseException ex) when (ex.IsBadRequest())
        {
            throw new ArgumentException($"Holding '{cph}' is not a valid CPH.", ex);
        }
    }

    /// <inheritdoc />
    public async Task<KrdsPaginatedResult<KrdsHolding>> SearchHoldingsAsync(
        KrdsHoldingSearch search,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        try
        {
            return await circuitBreakerStrategyFactory
                .BuildCircuitBreakerStrategy()
                .WithCircuitKey("search-holdings-from-krds")
                .WithCancellationToken(cancellationToken)
                .WithAction(async ct =>
                {
                    var response = await restStrategyFactory
                        .BuildRestStrategy()
                        .WithCancellationToken(ct)
                        .WithTimeout(options.Value.SearchHoldingsTimeout)
                        .WithActionDescription("Search holdings")
                        .WithResourceUrl("api/v2/holdings")
                        .WithGet()
                        .WithQueryParameter(() => !string.IsNullOrWhiteSpace(search.Search), "search", search.Search!)
                        .WithQueryParameter(
                            () => search.Page.HasValue,
                            "page",
                            search.Page?.ToString(CultureInfo.InvariantCulture)!)
                        .WithQueryParameter(
                            () => search.PageSize.HasValue,
                            "pageSize",
                            search.PageSize?.ToString(CultureInfo.InvariantCulture)!)
                        .WithQueryParameter(() => !string.IsNullOrWhiteSpace(search.Sort), "sort", search.Sort!)
                        .WithQueryParameter(() => !string.IsNullOrWhiteSpace(search.Order), "order", search.Order!)
                        .ExecuteAndTransform<KrdsPaginatedResult<KrdsHolding>, KrdsPaginatedResult<KrdsHolding>>(
                            result => result);

                    LogRetrievedHoldings(response.Values?.Count ?? 0, response.Page, response.TotalPages);

                    return response;
                })
                .Execute<KrdsPaginatedResult<KrdsHolding>>();
        }
        catch (RestResponseException ex) when (ex.IsBadRequest())
        {
            throw new ArgumentException("Invalid search parameters provided to KRDS.", ex);
        }
    }

    /// <inheritdoc />
    public async Task<KrdsUserAccount> GetUserAccountAsync(
        string subject,
        CancellationToken cancellationToken = default)
    {
        // The V2 contract treats the subject as an opaque identity provider claim, so only blank values are rejected here.
        if (string.IsNullOrWhiteSpace(subject))
        {
            throw new ArgumentException("A subject is required.", nameof(subject));
        }

        try
        {
            return await circuitBreakerStrategyFactory
                .BuildCircuitBreakerStrategy()
                .WithCircuitKey("get-user-account-from-krds")
                .WithCancellationToken(cancellationToken)
                .WithAction(async ct =>
                {
                    var response = await restStrategyFactory
                        .BuildRestStrategy()
                        .WithCancellationToken(ct)
                        .WithTimeout(options.Value.GetUserAccountTimeout)
                        .WithActionDescription("Get user account")
                        .WithResourceUrl($"api/v2/user-accounts/{Uri.EscapeDataString(subject)}")
                        .WithGet()
                        .ExecuteAndTransform<KrdsUserAccount, KrdsUserAccount>(account => account);

                    LogRetrievedUserAccount(response.CphAssociations?.Count ?? 0);

                    return response;
                })
                .Execute<KrdsUserAccount>();
        }
        catch (RestResponseException ex) when (ex.IsNotFound())
        {
            LogUserAccountNotKnownToKrds();
            throw new NotFoundException("The user was not found.");
        }
        catch (RestResponseException ex) when (ex.IsBadRequest() ||
                                               ex.IsUnprocessableEntity())
        {
            throw new ArgumentException("The subject is not valid.", nameof(subject), ex);
        }
    }

    /// <inheritdoc />
    public async Task<KrdsUserAccount> EnsureUserAccountAsync(
        KrdsEnsureUserAccountRequest request,
        CancellationToken cancellationToken = default)
    {
        var payload = Validate(request);

        try
        {
            return await circuitBreakerStrategyFactory
                .BuildCircuitBreakerStrategy()
                .WithCircuitKey("ensure-user-account-in-krds")
                .WithCancellationToken(cancellationToken)
                .WithAction(async ct =>
                {
                    var response = await restStrategyFactory
                        .BuildRestStrategy()
                        .WithCancellationToken(ct)
                        .WithTimeout(options.Value.EnsureUserAccountTimeout)
                        .WithActionDescription("Ensure user account")
                        .WithResourceUrl("api/v2/user-accounts")
                        .WithPost()
                        .WithPayload(payload)
                        .ExecuteAndTransform<KrdsUserAccount, KrdsUserAccount>(account => account);

                    LogEnsuredUserAccount(response.CphAssociations?.Count ?? 0);

                    return response;
                })
                .Execute<KrdsUserAccount>();
        }
        catch (RestResponseException ex) when (ex.IsBadRequest() ||
                                               ex.IsUnprocessableEntity())
        {
            throw new ArgumentException(
                "The user account was rejected by KRDS.",
                nameof(request),
                ex);
        }
        catch (RestResponseException ex) when (ex.IsConflict())
        {
            LogUserAccountConflict();
            throw new ConflictException("The email address is already associated with a different user account.");
        }
        catch (RestResponseException ex) when (ex.IsServiceUnavailable())
        {
            LogKrdsUnavailable("Ensure user account");
            throw new ServiceUnavailableException("KRDS is temporarily unavailable, try again later.", ex);
        }
    }

    private static KrdsEnsureUserAccountRequest Validate(KrdsEnsureUserAccountRequest? request)
    {
        // Mirrors the keeper-data-api validation so a bad request fails here with a 400, without an upstream call.
        // The messages name the field only, never its value, as the claims are personal data.
        if (request is null)
        {
            throw new ArgumentException("A request body is required.", nameof(request));
        }

        var sub = RequireClaim(request.Sub, "sub", MaxClaimLength);
        var email = RequireClaim(request.Email?.Trim(), "email", MaxEmailLength);
        var givenName = RequireClaim(request.GivenName, "given_name", MaxClaimLength);
        var familyName = RequireClaim(request.FamilyName, "family_name", MaxClaimLength);

        var at = email.IndexOf('@', StringComparison.Ordinal);
        if (at <= 0 || at != email.LastIndexOf('@') || at == email.Length - 1)
        {
            throw new ArgumentException("Claim 'email' must be a valid email address.", nameof(request));
        }

        return new KrdsEnsureUserAccountRequest(sub, email, givenName, familyName);
    }

    private static string RequireClaim(string? value, string name, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"Claim '{name}' is required.", name);
        }

        if (value.Length > maxLength)
        {
            throw new ArgumentException($"Claim '{name}' must be {maxLength} characters or fewer.", name);
        }

        return value;
    }

    private static void ValidateSegment(string value, Regex pattern, string name, string expected)
    {
        if (string.IsNullOrWhiteSpace(value) || !pattern.IsMatch(value))
        {
            throw new ArgumentException($"CPH segment '{name}' must be {expected}.", name);
        }
    }

    [GeneratedRegex("^[0-9]{2}$")]
    private static partial Regex CountySegment();

    [GeneratedRegex("^[0-9]{3}$")]
    private static partial Regex ParishSegment();

    [GeneratedRegex("^[0-9]{4}$")]
    private static partial Regex HoldingSegment();
}
