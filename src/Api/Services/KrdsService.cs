// <copyright file="KrdsService.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Services;

using Defra.Livestock.Api.Interfaces;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Models.Responses;
using Defra.Livestock.Integrations.Krds;
using Defra.Livestock.Integrations.Krds.Models;
using Defra.Livestock.Sdk.Strategies.Exceptions;
using Defra.Livestock.Sdk.Strategies.Validation;
using FluentValidation;

/// <summary>
/// Holdings and user accounts from the keeper data service (KRDS), shaped as the API's responses. The calls are made
/// by <see cref="IKrdsClient"/> in the KRDS integration; this class only checks the API's requests and maps the results.
/// </summary>
public sealed class KrdsService(
    IKrdsClient krdsClient,
    IValidator<HoldingSearchRequest> holdingSearchRequestValidator)
    : IKrdsService
{
    private const string KeeperRoleCode = "Keeper";

    /// <inheritdoc />
    public async Task<HoldingDetailedResponse> GetHoldingAsync(
        string county,
        string parish,
        string holding,
        CancellationToken cancellationToken = default)
    {
        var krdsHolding = await krdsClient.GetHoldingAsync(county, parish, holding, cancellationToken);
        return ToHoldingDetailedResponse($"{county}/{parish}/{holding}", krdsHolding);
    }

    /// <inheritdoc />
    public async Task<PaginatedResponse<HoldingResponse>> SearchHoldingsAsync(
        HoldingSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = await holdingSearchRequestValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            throw new RequestValidationException(
                [.. validation.Errors.Select(e => new RequestValidationFailure(e.PropertyName, e.ErrorMessage, e.AttemptedValue))]);
        }

        var result = await krdsClient.SearchHoldingsAsync(
            new KrdsHoldingSearch(request.Search, request.Page, request.PageSize, request.Sort, request.Order),
            cancellationToken);
        return ToPaginatedHoldingsResponse(result);
    }

    /// <inheritdoc />
    public async Task<UserDetailsResponse> GetUserAccountAsync(
        string subject,
        CancellationToken cancellationToken = default)
    {
        var account = await krdsClient.GetUserAccountAsync(subject, cancellationToken);
        return ToUserDetailsResponse(subject, account);
    }

    /// <inheritdoc />
    public async Task<UserDetailsResponse> EnsureUserAccountAsync(
        CreateUserRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            throw new ArgumentException("A request body is required.", nameof(request));
        }

        // The claims are checked by the client, as KRDS checks them, before anything is sent.
        var account = await krdsClient.EnsureUserAccountAsync(
            new KrdsEnsureUserAccountRequest(request.Sub!, request.Email!, request.GivenName!, request.FamilyName!),
            cancellationToken);
        return ToUserDetailsResponse(request.Sub!, account);
    }

    private static UserDetailsResponse ToUserDetailsResponse(string subject, KrdsUserAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);

        return new UserDetailsResponse
        {
            Subject = string.IsNullOrWhiteSpace(account.Subject) ? subject : account.Subject,
            Email = account.Email ?? string.Empty,
            FirstName = account.FirstName,
            LastName = account.LastName,
            DisplayName = account.DisplayName,
            Cphs = (account.CphAssociations ?? [])
                .Where(association => !string.IsNullOrWhiteSpace(association.CphNumber))
                .DistinctBy(association => (association.CphNumber, association.Role))
                .Select(association => new UserCphResponse
                {
                    Cph = association.CphNumber!,
                    HoldingId = association.HoldingId,
                    HoldingName = association.HoldingName,
                    Role = association.Role ?? string.Empty,
                })
                .ToList(),
        };
    }

    private static HoldingResponse ToHoldingResponse(string cph, KrdsHolding holding)
    {
        ArgumentNullException.ThrowIfNull(holding);

        return new HoldingResponse
        {
            Cph = string.IsNullOrWhiteSpace(holding.Identifier) ? cph : holding.Identifier,
            Name = holding.Name,
            HoldingType = holding.HoldingType,
            StartDate = holding.StartDate,
            EndDate = holding.EndDate,
            Active = IsHoldingActive(holding),
            Address = ToAddressLines(holding.Location?.Address),
            CorrespondenceAddress = ToAddressLines(holding.Location?.CorrespondenceAddress),
            KeeperName = holding.Associations?
                .FirstOrDefault(association => association.Roles?.Any(role =>
                    string.Equals(role.Code, KeeperRoleCode, StringComparison.OrdinalIgnoreCase)) == true)?
                .Name,
        };
    }

    private static List<string> ToAddressLines(KrdsAddress? address) =>
    [
        .. new[]
            {
                address?.AddressLine1, address?.AddressLine2, address?.PostTown, address?.Locality,
                address?.Postcode, address?.Country,
            }
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => line!.Trim()),
    ];

    private static bool IsHoldingActive(KrdsHolding holding)
    {
        var utcNow = DateTimeOffset.UtcNow;

        if (holding.StartDate is not null && utcNow < holding.StartDate.Value.ToUniversalTime())
        {
            return false;
        }

        return holding.EndDate is null || utcNow <= holding.EndDate.Value.ToUniversalTime();
    }

    private static HoldingDetailedResponse ToHoldingDetailedResponse(string cph, KrdsHolding holding)
    {
        var baseResponse = ToHoldingResponse(cph, holding);

        return new HoldingDetailedResponse
        {
            Cph = baseResponse.Cph,
            Name = baseResponse.Name,
            HoldingType = baseResponse.HoldingType,
            StartDate = baseResponse.StartDate,
            EndDate = baseResponse.EndDate,
            Active = baseResponse.Active,
            Address = baseResponse.Address,
            CorrespondenceAddress = baseResponse.CorrespondenceAddress,
            KeeperName = baseResponse.KeeperName,
            HerdMarks =
            [
                .. (holding.Marks ?? [])
                .Where(mark => mark.EndDate is null && !string.IsNullOrWhiteSpace(mark.Mark))
                .Select(mark => new HoldingMarkResponse
                {
                    Mark = mark.Mark, StartDate = mark.StartDate, EndDate = mark.EndDate, Species = mark.Species ?? [],
                }),
            ],
            AllowedSpecies =
                (holding.AllowedSpecies ?? []).Where(species => !string.IsNullOrWhiteSpace(species)).ToList(),
            Associations =
            [
                .. (holding.Associations ?? [])
                .Select(association => new HoldingAssociationResponse
                {
                    CustomerNumber = association.CustomerNumber,
                    Title = association.Title,
                    FirstName = association.FirstName,
                    LastName = association.LastName,
                    Name = association.Name,
                    PartyType = association.PartyType,
                    Email = association.Email,
                    Mobile = association.Mobile,
                    Telephone = association.Telephone,
                    Address =
                    [
                        .. new[]
                            {
                                association.Address?.AddressLine1, association.Address?.AddressLine2,
                                association.Address?.AddressTown, association.Address?.AddressLocality,
                                association.Address?.AddressNation, association.Address?.AddressPostcode,
                                association.Address?.AddressCountryCode,
                            }
                            .Where(line => !string.IsNullOrWhiteSpace(line))
                            .Select(line => line!.Trim()),
                    ],
                    Roles =
                    [
                        .. (association.Roles ?? [])
                        .Select(role => new HoldingRoleResponse { Code = role.Code, Species = role.Species ?? [], }),
                    ],
                }),
            ],
        };
    }

    private static PaginatedResponse<HoldingResponse> ToPaginatedHoldingsResponse(
        KrdsPaginatedResult<KrdsHolding> result)
    {
        return new PaginatedResponse<HoldingResponse>
        {
            Count = result.Count,
            TotalCount = result.TotalCount,
            Page = result.Page,
            PageSize = result.PageSize,
            TotalPages = result.TotalPages,
            HasNextPage = result.HasNextPage,
            HasPreviousPage = result.HasPreviousPage,
            Items =
            [
                .. (result.Values ?? [])
                .Select(holding => ToHoldingResponse(holding.Identifier ?? string.Empty, holding)),
            ],
        };
    }
}
