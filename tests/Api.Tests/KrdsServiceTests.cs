// <copyright file="KrdsServiceTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using System.Globalization;
using System.Net;
using System.Text.Json;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Models.Responses;
using Defra.Livestock.Api.Services;
using Defra.Livestock.Api.Tests.Upstream;
using Defra.Livestock.Api.Validation;
using Defra.Livestock.Integrations.Krds;
using Defra.Livestock.Integrations.Krds.Models;
using Defra.Livestock.Sdk.Core.Exceptions;
using Defra.Livestock.Sdk.Strategies.Exceptions;
using Defra.Livestock.Sdk.Strategies.Operations;
using Defra.Livestock.Sdk.Strategies.Operations.Resilience.CircuitBreaker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using static System.Text.Encoding;
using Convert = System.Convert;

public class KrdsServiceTests
{
    private const string OakfieldHolding = """
                                           {
                                             "identifier": "22/001/0001",
                                             "holdingType": "AH",
                                             "name": "Oakfield Farm",
                                             "startDate": "2010-04-01T00:00:00Z",
                                             "endDate": null,
                                             "location": {
                                               "osMapReference": "SJ4912",
                                               "easting": 349120,
                                               "northing": 312450,
                                               "address": {
                                                 "udprn": "12345678",
                                                 "addressLine1": "Oakfield Farm",
                                                 "addressLine2": "Church Lane",
                                                 "postTown": "Shrewsbury",
                                                 "locality": "Shropshire",
                                                 "postcode": "SY4 1AB",
                                                 "country": "England"
                                               },
                                               "correspondenceAddress": {
                                                 "udprn": "87654321",
                                                 "addressLine1": "PO Box 12",
                                                 "addressLine2": "High Street",
                                                 "postTown": "Ludlow",
                                                 "locality": "Shropshire",
                                                 "postcode": "SY8 1AA",
                                                 "country": "England"
                                               }
                                             },
                                             "associations": [
                                               {
                                                 "customerNumber": "CUST0001",
                                                 "title": null,
                                                 "firstName": "Oakfield",
                                                 "lastName": "Farmer",
                                                 "name": "Oakfield Farmer",
                                                 "partyType": "Individual",
                                                 "email": "oakfield.farmer@oakhill-farms.co.uk",
                                                 "mobile": null,
                                                 "telephone": null,
                                                 "address": {
                                                   "addressLine1": "Oakfield Farm",
                                                   "addressLine2": "Church Lane",
                                                   "addressTown": "Shrewsbury",
                                                   "addressLocality": "Shropshire",
                                                   "addressNation": "England",
                                                   "addressPostcode": "SY4 1AB",
                                                   "addressCountryCode": "GBR"
                                                 },
                                                 "roles": [ { "code": "Keeper", "species": ["Cattle"] } ]
                                               }
                                             ],
                                             "allowedSpecies": ["Cattle"],
                                             "marks": [
                                               { "mark": "UK 324537", "startDate": "2010-04-01T00:00:00Z", "endDate": null, "species": ["Cattle"] },
                                               { "mark": "UK 111111", "startDate": "2000-01-01T00:00:00Z", "endDate": "2009-12-31T00:00:00Z", "species": ["Cattle"] }
                                             ]
                                           }
                                           """;

    private const string PaginatedHoldingsResponse = $$"""
                                                       {
                                                         "count": 1,
                                                         "totalCount": 10,
                                                         "values": [
                                                           {{OakfieldHolding}}
                                                         ],
                                                         "page": 2,
                                                         "pageSize": 1,
                                                         "totalPages": 10,
                                                         "hasNextPage": true,
                                                         "hasPreviousPage": true,
                                                         "nextCursor": "cursor123"
                                                       }
                                                       """;

    private const string OakfieldSubject = "0b6f2f0e-3c1a-4e8e-9d4b-2f6a1c9e7d51";

    // Duplicate CPH + role pairs are collapsed, as the fake's cph-associations route does.
    private const string OakfieldUserAccount = """
                                               {
                                                 "id": "7d7f4c2a-0000-4000-8000-000000000001",
                                                 "subject": "0b6f2f0e-3c1a-4e8e-9d4b-2f6a1c9e7d51",
                                                 "email": "oakfield.farmer@oakhill-farms.co.uk",
                                                 "firstName": "Oakfield",
                                                 "lastName": "Farmer",
                                                 "displayName": "Oakfield Farmer",
                                                 "cphAssociations": [
                                                   { "id": "a1", "cphNumber": "22/001/0001", "role": "Keeper", "partyId": null, "holdingId": "holding-0001", "holdingName": "Oakfield Farm" },
                                                   { "id": "a2", "cphNumber": "22/001/0001", "role": "Keeper", "partyId": null, "holdingId": "holding-0001", "holdingName": "Oakfield Farm" },
                                                   { "id": "a3", "cphNumber": "22/002/0002", "role": "Keeper", "partyId": null, "holdingId": null, "holdingName": null }
                                                 ],
                                                 "associationsRefreshedDate": "2026-09-29T09:00:00Z",
                                                 "lastUpdatedDate": "2026-09-29T09:00:00Z"
                                               }
                                               """;

    private const string TestClient = "krds-client";
    private static readonly string TestPassphrase = TestSecrets.Create();
    private static readonly string TestGatewayKey = TestSecrets.Create();

    private static readonly KrdsApiOptions Options = new()
    {
        BaseUrl = "http://fake-service.test/krds",
        ClientId = TestClient,
        ClientSecret = TestPassphrase,
        CircuitBreakerConsecutiveFailureThreshold = 5,
    };

    private readonly StubHttpMessageHandler handler = new();

    [Fact]
    public async Task GetHoldingAsync_CallsHoldingsEndpointWithBasicAuth()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldHolding);

        var service = CreateService();

        // Act
        await service.GetHoldingAsync("22", "001", "0001", TestContext.Current.CancellationToken);

        // Assert
        var request = handler.Requests.ShouldHaveSingleItem();

        request.Method.ShouldBe(HttpMethod.Get);
        request.RequestUri!.ToString().ShouldBe("http://fake-service.test/krds/api/v2/holdings/22/001/0001");
        request.Headers.Authorization!.Scheme.ShouldBe("Basic");
        request.Headers.Authorization.Parameter.ShouldBe(Convert.ToBase64String(UTF8.GetBytes($"{TestClient}:{TestPassphrase}")));
    }

    [Fact]
    public async Task GetHoldingAsync_SendsGatewayApiKeyAlongsideBasicAuthWhenConfigured()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldHolding);

        var service = CreateService(WithGatewayKey());

        // Act
        await service.GetHoldingAsync("22", "001", "0001", TestContext.Current.CancellationToken);

        // Assert
        var request = handler.Requests.ShouldHaveSingleItem();
        request.Headers.GetValues("x-api-key").ShouldHaveSingleItem().ShouldBe(TestGatewayKey);
        request.Headers.Authorization!.Scheme.ShouldBe("Basic");
    }

    [Fact]
    public async Task GetHoldingAsync_SendsNoGatewayApiKeyWhenNotConfigured()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldHolding);

        var service = CreateService();

        // Act
        await service.GetHoldingAsync("22", "001", "0001", TestContext.Current.CancellationToken);

        // Assert
        handler.Requests.ShouldHaveSingleItem().Headers.Contains("x-api-key").ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetHoldingAsync_SendsNoGatewayApiKeyWhenGatewayApiKeyIsBlank(string gatewayApiKey)
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldHolding);

        var service = CreateService(WithGatewayKey(gatewayApiKey));

        // Act
        await service.GetHoldingAsync("22", "001", "0001", TestContext.Current.CancellationToken);

        // Assert
        handler.Requests.ShouldHaveSingleItem().Headers.Contains("x-api-key").ShouldBeFalse();
    }

    [Fact]
    public async Task SearchHoldingsAsync_SendsGatewayApiKeyWhenConfigured()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, PaginatedHoldingsResponse);

        var service = CreateService(WithGatewayKey());

        // Act
        await service.SearchHoldingsAsync(new HoldingSearchRequest(), TestContext.Current.CancellationToken);

        // Assert
        var request = handler.Requests.ShouldHaveSingleItem();

        request.Headers.GetValues("x-api-key").ShouldHaveSingleItem().ShouldBe(TestGatewayKey);
        request.Headers.Authorization!.Scheme.ShouldBe("Basic");
    }

    [Fact]
    public async Task SearchHoldingsAsync_SendsNoGatewayApiKeyWhenNotConfigured()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, PaginatedHoldingsResponse);

        var service = CreateService();

        // Act
        await service.SearchHoldingsAsync(new HoldingSearchRequest(), TestContext.Current.CancellationToken);

        // Assert
        handler.Requests.ShouldHaveSingleItem().Headers.Contains("x-api-key").ShouldBeFalse();
    }

    [Fact]
    public async Task GetUserAccountAsync_SendsGatewayApiKeyWhenConfigured()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldUserAccount);

        var service = CreateService(WithGatewayKey());

        // Act
        await service.GetUserAccountAsync(OakfieldSubject, TestContext.Current.CancellationToken);

        // Assert
        handler.Requests.ShouldHaveSingleItem().Headers.GetValues("x-api-key").ShouldHaveSingleItem().ShouldBe(TestGatewayKey);
    }

    [Fact]
    public async Task GetUserAccountAsync_SendsNoGatewayApiKeyWhenNotConfigured()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldUserAccount);

        var service = CreateService();

        // Act
        await service.GetUserAccountAsync(OakfieldSubject, TestContext.Current.CancellationToken);

        // Assert
        handler.Requests.ShouldHaveSingleItem().Headers.Contains("x-api-key").ShouldBeFalse();
    }

    [Fact]
    public async Task EnsureUserAccountAsync_SendsGatewayApiKeyWhenConfigured()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldUserAccount);

        var service = CreateService(WithGatewayKey());

        // Act
        await service.EnsureUserAccountAsync(OakfieldClaims(), TestContext.Current.CancellationToken);

        // Assert
        handler.Requests.ShouldHaveSingleItem().Headers.GetValues("x-api-key").ShouldHaveSingleItem().ShouldBe(TestGatewayKey);
    }

    [Fact]
    public async Task EnsureUserAccountAsync_SendsNoGatewayApiKeyWhenNotConfigured()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldUserAccount);

        var service = CreateService();

        // Act
        await service.EnsureUserAccountAsync(OakfieldClaims(), TestContext.Current.CancellationToken);

        // Assert
        handler.Requests.ShouldHaveSingleItem().Headers.Contains("x-api-key").ShouldBeFalse();
    }

    [Fact]
    public async Task GetHoldingAsync_MapsHoldingDetailsWithoutKeeperContactDetails()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldHolding);

        var service = CreateService();

        // Act
        var holding = await service.GetHoldingAsync("22", "001", "0001", TestContext.Current.CancellationToken);

        // Assert
        holding.Cph.ShouldBe("22/001/0001");
        holding.Name.ShouldBe("Oakfield Farm");
        holding.HoldingType.ShouldBe("AH");
        holding.StartDate.ShouldBe(DateTimeOffset.Parse("2010-04-01T00:00:00Z", CultureInfo.InvariantCulture));
        holding.EndDate.ShouldBeNull();
        holding.Active.ShouldBeTrue();
        holding.Address.ShouldBe(["Oakfield Farm", "Church Lane", "Shrewsbury", "Shropshire", "SY4 1AB", "England"]);
        holding.CorrespondenceAddress.ShouldBe(["PO Box 12", "High Street", "Ludlow", "Shropshire", "SY8 1AA", "England"]);
        holding.KeeperName.ShouldBe("Oakfield Farmer");

        var item = holding.HerdMarks.ShouldHaveSingleItem();

        item.Mark.ShouldBe("UK 324537");
        holding.HerdMarks[0].StartDate.ShouldBe(DateTimeOffset.Parse("2010-04-01T00:00:00Z", CultureInfo.InvariantCulture));
        holding.HerdMarks[0].EndDate.ShouldBeNull();
        holding.HerdMarks[0].Species.ShouldBe(["Cattle"]);
        holding.AllowedSpecies.ShouldBe(["Cattle"]);

        var association = holding.Associations.ShouldHaveSingleItem();

        association.CustomerNumber.ShouldBe("CUST0001");
        association.FirstName.ShouldBe("Oakfield");
        association.LastName.ShouldBe("Farmer");
        association.Name.ShouldBe("Oakfield Farmer");
        association.PartyType.ShouldBe("Individual");
        association.Email.ShouldBe("oakfield.farmer@oakhill-farms.co.uk");
        association.Address.ShouldBe(["Oakfield Farm", "Church Lane", "Shrewsbury", "Shropshire", "England", "SY4 1AB", "GBR"]);
        association.Roles.ShouldNotBeNull();
        association.Roles.ShouldHaveSingleItem();
        association.Roles[0].Code.ShouldBe("Keeper");
    }

    [Fact]
    public async Task SearchHoldingsAsync_CallsHoldingsEndpointWithBasicAuthAndQueryParameters()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, PaginatedHoldingsResponse);
        var service = CreateService();

        var request = new HoldingSearchRequest(
            Search: "Oakfield",
            Page: 2,
            PageSize: 1,
            Sort: "asc",
            Order: "name");

        // Act
        await service.SearchHoldingsAsync(request, TestContext.Current.CancellationToken);

        // Assert
        var sentRequest = handler.Requests.ShouldHaveSingleItem();

        sentRequest.Method.ShouldBe(HttpMethod.Get);
        sentRequest.Headers.Authorization!.Scheme.ShouldBe("Basic");
        sentRequest.Headers.Authorization.Parameter.ShouldBe(Convert.ToBase64String(UTF8.GetBytes($"{TestClient}:{TestPassphrase}")));
        sentRequest.RequestUri!.AbsolutePath.ShouldBe("/krds/api/v2/holdings");

        var query = System.Web.HttpUtility.ParseQueryString(sentRequest.RequestUri.Query);

        query["search"].ShouldBe("Oakfield");
        query["page"].ShouldBe("2");
        query["pageSize"].ShouldBe("1");
        query["sort"].ShouldBe("asc");
        query["order"].ShouldBe("name");
    }

    [Fact]
    public async Task SearchHoldingsAsync_MapsPaginatedHoldingsWithoutAssociations()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, PaginatedHoldingsResponse);

        var service = CreateService();

        var request = new HoldingSearchRequest(Search: "Oakfield");

        // Act
        var result = await service.SearchHoldingsAsync(request, TestContext.Current.CancellationToken);

        // Assert
        result.Count.ShouldBe(1);
        result.TotalCount.ShouldBe(10);
        result.Page.ShouldBe(2);
        result.PageSize.ShouldBe(1);
        result.TotalPages.ShouldBe(10);
        result.HasNextPage.ShouldBeTrue();
        result.HasPreviousPage.ShouldBeTrue();

        var holding = result.Items.ShouldHaveSingleItem();

        holding.Cph.ShouldBe("22/001/0001");
        holding.Name.ShouldBe("Oakfield Farm");
        holding.HoldingType.ShouldBe("AH");
        holding.StartDate.ShouldBe(DateTimeOffset.Parse("2010-04-01T00:00:00Z", CultureInfo.InvariantCulture));
        holding.EndDate.ShouldBeNull();
        holding.Active.ShouldBeTrue();
        holding.Address.ShouldBe(["Oakfield Farm", "Church Lane", "Shrewsbury", "Shropshire", "SY4 1AB", "England"]);
        holding.KeeperName.ShouldBe("Oakfield Farmer");
        (holding.GetType().GetProperty("Associations") is not null && holding is HoldingDetailedResponse).ShouldBeFalse();
        (holding.GetType().GetProperty("HerdMarks") is not null && holding is HoldingDetailedResponse).ShouldBeFalse();
        (holding.GetType().GetProperty("AllowedSpecies") is not null && holding is HoldingDetailedResponse).ShouldBeFalse();
    }

    [Fact]
    public async Task SearchHoldingsAsync_HandlesEmptyHoldingsResult()
    {
        // Arrange
        handler.RespondWith(
            HttpStatusCode.OK,
            """{"count":0,"totalCount":0,"values":[],"page":1,"pageSize":10,"totalPages":0,"hasNextPage":false,"hasPreviousPage":false,"nextCursor":null}""");

        var service = CreateService();

        // Act
        var result =
            await service.SearchHoldingsAsync(new HoldingSearchRequest(), TestContext.Current.CancellationToken);

        // Assert
        result.Count.ShouldBe(0);
        result.TotalCount.ShouldBe(0);
        result.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task SearchHoldingsAsync_ThrowsArgumentException_WhenKrdsReturns400()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.BadRequest, """{"title":"Bad Request","status":400}""");

        var service = CreateService();

        // Act & Assert
        await Should.ThrowAsync<ArgumentException>(() =>
            service.SearchHoldingsAsync(new HoldingSearchRequest(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetHoldingAsync_ReturnsEmptyCorrespondenceAddressWhenAllFieldsNull()
    {
        // Arrange
        handler.RespondWith(
            HttpStatusCode.OK,
            """{"identifier":"22/099/0099","holdingType":"AH","name":null,"location":{"address":null,"correspondenceAddress":{"udprn":null,"addressLine1":null,"addressLine2":null,"postTown":null,"locality":null,"postcode":null,"country":null}},"associations":[],"allowedSpecies":[],"marks":[]}""");
        var service = CreateService();

        // Act
        var holding = await service.GetHoldingAsync("22", "099", "0099", TestContext.Current.CancellationToken);

        // Assert
        holding.CorrespondenceAddress.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetHoldingAsync_ReturnsEmptyCorrespondenceAddressWhenAbsent()
    {
        // Arrange
        handler.RespondWith(
            HttpStatusCode.OK,
            """{"identifier":"22/099/0099","holdingType":"AH","name":null,"location":{"address":null},"associations":[],"allowedSpecies":[],"marks":[]}""");
        var service = CreateService();

        // Act
        var holding = await service.GetHoldingAsync("22", "099", "0099", TestContext.Current.CancellationToken);

        // Assert
        holding.CorrespondenceAddress.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetHoldingAsync_HandlesHoldingWithoutAddressOrAssociations()
    {
        // Arrange
        handler.RespondWith(
            HttpStatusCode.OK,
            """{"identifier":"22/099/0099","holdingType":"AH","name":null,"location":null,"associations":[],"allowedSpecies":[],"marks":[]}""");

        var service = CreateService();

        // Act
        var holding = await service.GetHoldingAsync("22", "099", "0099", TestContext.Current.CancellationToken);

        // Assert
        holding.Cph.ShouldBe("22/099/0099");
        holding.Name.ShouldBeNull();
        holding.Address.ShouldBeEmpty();
        holding.CorrespondenceAddress.ShouldBeEmpty();
        holding.KeeperName.ShouldBeNull();
        holding.StartDate.ShouldBeNull();
        holding.EndDate.ShouldBeNull();
        holding.Active.ShouldBeTrue();
        holding.HerdMarks.ShouldBeEmpty();
        holding.AllowedSpecies.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetHoldingAsync_SetsActiveFalse_WhenStartDateIsInTheFuture()
    {
        // Arrange
        handler.RespondWith(
            HttpStatusCode.OK,
            """{"identifier":"22/099/0099","holdingType":"AH","name":"Future Start Farm","startDate":"2099-01-01T00:00:00Z","endDate":null,"location":null,"associations":[],"allowedSpecies":[],"marks":[]}""");

        var service = CreateService();

        // Act
        var holding = await service.GetHoldingAsync("22", "099", "0099", TestContext.Current.CancellationToken);

        // Assert
        holding.Cph.ShouldBe("22/099/0099");
        holding.StartDate.ShouldBe(DateTimeOffset.Parse("2099-01-01T00:00:00Z", CultureInfo.InvariantCulture));
        holding.EndDate.ShouldBeNull();
        holding.Active.ShouldBeFalse();
    }

    [Fact]
    public async Task GetHoldingAsync_SetsActiveFalse_WhenEndDateIsInThePast()
    {
        // Arrange
        handler.RespondWith(
            HttpStatusCode.OK,
            """{"identifier":"22/099/0099","holdingType":"AH","name":"Old Farm","startDate":"2010-01-01T00:00:00Z","endDate":"2020-01-01T00:00:00Z","location":null,"associations":[],"allowedSpecies":[],"marks":[]}""");

        var service = CreateService();

        // Act
        var holding = await service.GetHoldingAsync("22", "099", "0099", TestContext.Current.CancellationToken);

        // Assert
        holding.Cph.ShouldBe("22/099/0099");
        holding.StartDate.ShouldBe(DateTimeOffset.Parse("2010-01-01T00:00:00Z", CultureInfo.InvariantCulture));
        holding.EndDate.ShouldBe(DateTimeOffset.Parse("2020-01-01T00:00:00Z", CultureInfo.InvariantCulture));
        holding.Active.ShouldBeFalse();
    }

    [Fact]
    public async Task GetHoldingAsync_SetsActiveTrue_WhenEndDateIsInTheFuture()
    {
        // Arrange
        handler.RespondWith(
            HttpStatusCode.OK,
            """{"identifier":"22/099/0099","holdingType":"AH","name":"Future Farm","startDate":"2010-01-01T00:00:00Z","endDate":"2099-12-31T23:59:59Z","location":null,"associations":[],"allowedSpecies":[],"marks":[]}""");

        var service = CreateService();

        // Act
        var holding = await service.GetHoldingAsync("22", "099", "0099", TestContext.Current.CancellationToken);

        // Assert
        holding.Cph.ShouldBe("22/099/0099");
        holding.StartDate.ShouldBe(DateTimeOffset.Parse("2010-01-01T00:00:00Z", CultureInfo.InvariantCulture));
        holding.EndDate.ShouldBe(DateTimeOffset.Parse("2099-12-31T23:59:59Z", CultureInfo.InvariantCulture));
        holding.Active.ShouldBeTrue();
    }

    [Fact]
    public async Task SearchHoldingsAsync_MapsActiveFlagCorrectly()
    {
        // Arrange
        handler.RespondWith(
            HttpStatusCode.OK,
#pragma warning disable SA1118
            """
            {
              "count": 3,
              "totalCount": 3,
              "values": [
                {
                  "identifier": "22/001/0001",
                  "holdingType": "AH",
                  "name": "Past Holding",
                  "startDate": "2010-01-01T00:00:00Z",
                  "endDate": "2020-01-01T00:00:00Z"
                },
                {
                  "identifier": "22/001/0002",
                  "holdingType": "AH",
                  "name": "Future Start Holding",
                  "startDate": "2099-01-01T00:00:00Z",
                  "endDate": null
                },
                {
                  "identifier": "22/001/0003",
                  "holdingType": "AH",
                  "name": "Active Holding",
                  "startDate": "2010-01-01T00:00:00Z",
                  "endDate": "2099-12-31T23:59:59Z"
                }
              ],
              "page": 1,
              "pageSize": 10,
              "totalPages": 1,
              "hasNextPage": false,
              "hasPreviousPage": false
            }
            """);
#pragma warning restore SA1118

        var service = CreateService();

        // Act
        var result =
            await service.SearchHoldingsAsync(new HoldingSearchRequest(), TestContext.Current.CancellationToken);

        // Assert
        result.Count.ShouldBe(3);
        result.Items[0].Active.ShouldBeFalse();
        result.Items[1].Active.ShouldBeFalse();
        result.Items[2].Active.ShouldBeTrue();
    }

    [Fact]
    public async Task GetHoldingAsync_ThrowsNotFound_WhenKrdsReturns404()
    {
        // Arrange
        handler.RespondWith(
            HttpStatusCode.NotFound,
            """{"title":"Not Found","status":404,"detail":"CPH not in the snapshot."}""");

        var service = CreateService();

        // Act & Assert
        await Should.ThrowAsync<NotFoundException>(() =>
            service.GetHoldingAsync("22", "050", "0050", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetHoldingAsync_ThrowsArgumentException_WhenKrdsReturns400()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.BadRequest, """{"title":"Bad Request","status":400}""");

        var service = CreateService();

        // Act & Assert
        await Should.ThrowAsync<ArgumentException>(() =>
            service.GetHoldingAsync("22", "001", "0001", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("2", "001", "0001")]
    [InlineData("22", "01", "0001")]
    [InlineData("22", "001", "001")]
    [InlineData("AB", "001", "0001")]
    [InlineData("", "001", "0001")]
    public async Task GetHoldingAsync_RejectsMalformedCphSegmentsWithoutCallingUpstream(
        string county,
        string parish,
        string holding)
    {
        // Arrange
        var service = CreateService();

        // Act & Assert
        await Should.ThrowAsync<ArgumentException>(() =>
            service.GetHoldingAsync(county, parish, holding, TestContext.Current.CancellationToken));

        // Assert
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetUserAccountAsync_CallsUserAccountsEndpointWithBasicAuth()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldUserAccount);

        var service = CreateService();

        // Act
        await service.GetUserAccountAsync(OakfieldSubject, TestContext.Current.CancellationToken);

        // Assert
        var request = handler.Requests.ShouldHaveSingleItem();

        request.Method.ShouldBe(HttpMethod.Get);
        request.RequestUri!.ToString().ShouldBe($"http://fake-service.test/krds/api/v2/user-accounts/{OakfieldSubject}");
        request.Headers.Authorization!.Scheme.ShouldBe("Basic");
        request.Headers.Authorization.Parameter.ShouldBe(Convert.ToBase64String(UTF8.GetBytes($"{TestClient}:{TestPassphrase}")));
    }

    [Fact]
    public async Task GetUserAccountAsync_PercentEncodesTheSubject()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldUserAccount);

        var service = CreateService();

        // Act
        await service.GetUserAccountAsync("idp|user/1 2", TestContext.Current.CancellationToken);

        // Assert
        var request = handler.Requests.ShouldHaveSingleItem();
        request.RequestUri!.AbsolutePath.ShouldBe("/krds/api/v2/user-accounts/idp%7Cuser%2F1%202");
    }

    [Fact]
    public async Task GetUserAccountAsync_MapsUserDetailsAndCphs()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldUserAccount);

        var service = CreateService();

        // Act
        var user = await service.GetUserAccountAsync(OakfieldSubject, TestContext.Current.CancellationToken);

        // Assert
        user.Subject.ShouldBe(OakfieldSubject);
        user.Email.ShouldBe("oakfield.farmer@oakhill-farms.co.uk");
        user.FirstName.ShouldBe("Oakfield");
        user.LastName.ShouldBe("Farmer");
        user.DisplayName.ShouldBe("Oakfield Farmer");
        var cphs = user.Cphs.ToList();
        cphs.Count.ShouldBe(2);
        cphs[0].Cph.ShouldBe("22/001/0001");
        cphs[0].HoldingId.ShouldBe("holding-0001");
        cphs[0].HoldingName.ShouldBe("Oakfield Farm");
        cphs[0].Role.ShouldBe("Keeper");
        cphs[1].Cph.ShouldBe("22/002/0002");
        cphs[1].HoldingId.ShouldBeNull();
        cphs[1].HoldingName.ShouldBeNull();
        cphs[1].Role.ShouldBe("Keeper");
    }

    [Fact]
    public async Task GetUserAccountAsync_HandlesAccountWithNullableFieldsUnset()
    {
        // Arrange
        handler.RespondWith(
            HttpStatusCode.OK,
            $$"""{"id":"a1","subject":"{{OakfieldSubject}}","email":"new.keeper@example.com","firstName":null,"lastName":null,"displayName":null,"cphAssociations":[],"associationsRefreshedDate":null,"lastUpdatedDate":"2026-09-29T10:00:00Z"}""");

        var service = CreateService();

        // Act
        var user = await service.GetUserAccountAsync(OakfieldSubject, TestContext.Current.CancellationToken);

        // Assert
        user.Email.ShouldBe("new.keeper@example.com");
        user.FirstName.ShouldBeNull();
        user.LastName.ShouldBeNull();
        user.DisplayName.ShouldBeNull();
        user.Cphs.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetUserAccountAsync_ThrowsNotFound_WhenKrdsReturns404()
    {
        // Arrange
        handler.RespondWith(
            HttpStatusCode.NotFound,
            """{"title":"Not Found","status":404,"detail":"The subject is not recognised."}""");

        var service = CreateService();

        // Act & Assert
        var exception = await Should.ThrowAsync<NotFoundException>(() =>
            service.GetUserAccountAsync(OakfieldSubject, TestContext.Current.CancellationToken));

        // Assert
        // The message is logged and returned as the problem detail, so it must not carry the subject.
        exception.ToString().ShouldNotContain(OakfieldSubject, Case.Sensitive);
    }

    [Fact]
    public async Task GetUserAccountAsync_ThrowsArgumentException_WhenKrdsReturns422()
    {
        // Arrange
        handler.RespondWith(
            HttpStatusCode.UnprocessableEntity,
            """{"title":"Unprocessable Entity","status":422,"errors":{"subject":["subject must be a valid identity provider subject claim."]}}""");

        var service = CreateService();

        // Act & Assert
        var exception = await Should.ThrowAsync<ArgumentException>(() =>
            service.GetUserAccountAsync("not-a-uuid", TestContext.Current.CancellationToken));

        // Assert
        exception.ToString().ShouldNotContain("not-a-uuid", Case.Sensitive);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task GetUserAccountAsync_DoesNotTranslateUpstreamAuthOrServerFailuresIntoClientErrors(
        HttpStatusCode statusCode)
    {
        // Arrange
        handler.RespondWith(statusCode, """{"status":0}""");

        var service = CreateService();

        // Act & Assert
        var exception = await Should.ThrowAsync<Exception>(() =>
            service.GetUserAccountAsync(OakfieldSubject, TestContext.Current.CancellationToken));

        // Assert
        // Anything else falls through the exception handler as a 500, not a client error or the caller's own 401/403.
        (exception is ArgumentException or NotFoundException or UnauthorizedAccessException).ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetUserAccountAsync_RejectsBlankSubjectWithoutCallingUpstream(string subject)
    {
        // Arrange
        var service = CreateService();

        // Act & Assert
        await Should.ThrowAsync<ArgumentException>(() =>
            service.GetUserAccountAsync(subject, TestContext.Current.CancellationToken));

        // Assert
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task EnsureUserAccountAsync_PostsTheClaimsToUserAccountsWithBasicAuth()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.Created, OakfieldUserAccount);

        var service = CreateService();

        // Act
        await service.EnsureUserAccountAsync(OakfieldClaims(), TestContext.Current.CancellationToken);

        // Assert
        var request = handler.Requests.ShouldHaveSingleItem();

        request.Method.ShouldBe(HttpMethod.Post);
        request.RequestUri!.ToString().ShouldBe("http://fake-service.test/krds/api/v2/user-accounts");
        request.Headers.Authorization!.Scheme.ShouldBe("Basic");
        request.Headers.Authorization.Parameter.ShouldBe(Convert.ToBase64String(UTF8.GetBytes($"{TestClient}:{TestPassphrase}")));
        using var body = JsonDocument.Parse(handler.RequestBodies.ShouldHaveSingleItem()!);
        body.RootElement.GetProperty("sub").GetString().ShouldBe(OakfieldSubject);
        body.RootElement.GetProperty("email").GetString().ShouldBe("oakfield.farmer@oakhill-farms.co.uk");
        body.RootElement.GetProperty("given_name").GetString().ShouldBe("Oakfield");
        body.RootElement.GetProperty("family_name").GetString().ShouldBe("Farmer");
        body.RootElement.EnumerateObject().Count().ShouldBe(4);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Created)]
    public async Task EnsureUserAccountAsync_MapsTheReturnedAccount(HttpStatusCode statusCode)
    {
        // Arrange
        handler.RespondWith(statusCode, OakfieldUserAccount);

        var service = CreateService();

        // Act
        var user = await service.EnsureUserAccountAsync(OakfieldClaims(), TestContext.Current.CancellationToken);

        // Assert
        user.Subject.ShouldBe(OakfieldSubject);
        user.Email.ShouldBe("oakfield.farmer@oakhill-farms.co.uk");
        user.DisplayName.ShouldBe("Oakfield Farmer");
        user.Cphs.Select(cph => cph.Cph).ShouldBe(["22/001/0001", "22/002/0002"]);
    }

    [Fact]
    public async Task EnsureUserAccountAsync_TrimsTheEmail()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldUserAccount);

        var service = CreateService();
        var claims = OakfieldClaims();

        claims.Email = "  oakfield.farmer@oakhill-farms.co.uk ";

        // Act
        await service.EnsureUserAccountAsync(claims, TestContext.Current.CancellationToken);

        // Assert
        using var body = JsonDocument.Parse(handler.RequestBodies.ShouldHaveSingleItem()!);

        body.RootElement.GetProperty("email").GetString().ShouldBe("oakfield.farmer@oakhill-farms.co.uk");
    }

    [Theory]
    [InlineData(null, "oakfield.farmer@oakhill-farms.co.uk", "Oakfield", "Farmer")]
    [InlineData(OakfieldSubject, " ", "Oakfield", "Farmer")]
    [InlineData(OakfieldSubject, "oakfield.farmer@oakhill-farms.co.uk", "", "Farmer")]
    [InlineData(OakfieldSubject, "oakfield.farmer@oakhill-farms.co.uk", "Oakfield", null)]
    [InlineData(OakfieldSubject, "not-an-email", "Oakfield", "Farmer")]
    [InlineData(OakfieldSubject, "@oakhill-farms.co.uk", "Oakfield", "Farmer")]
    [InlineData(OakfieldSubject, "oakfield.farmer@", "Oakfield", "Farmer")]
    [InlineData(OakfieldSubject, "a@b@oakhill-farms.co.uk", "Oakfield", "Farmer")]
    public async Task EnsureUserAccountAsync_RejectsMissingOrInvalidClaimsWithoutCallingUpstream(
        string? sub,
        string? email,
        string? givenName,
        string? familyName)
    {
        // Arrange
        var service = CreateService();

        var claims = new CreateUserRequest { Sub = sub, Email = email, GivenName = givenName, FamilyName = familyName };

        // Act & Assert
        await Should.ThrowAsync<ArgumentException>(() =>
            service.EnsureUserAccountAsync(claims, TestContext.Current.CancellationToken));

        // Assert
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task EnsureUserAccountAsync_RejectsOverlongClaimsWithoutCallingUpstream()
    {
        // Arrange
        var service = CreateService();
        var tooLongName = OakfieldClaims();
        var tooLongEmail = OakfieldClaims();

        tooLongName.GivenName = new string('a', 257);
        tooLongEmail.Email = new string('a', 301) + "@oakhill-farms.co.uk"; // 321 characters

        // Act & Assert
        await Should.ThrowAsync<ArgumentException>(() =>
            service.EnsureUserAccountAsync(tooLongName, TestContext.Current.CancellationToken));

        await Should.ThrowAsync<ArgumentException>(() =>
            service.EnsureUserAccountAsync(tooLongEmail, TestContext.Current.CancellationToken));

        // Assert
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task EnsureUserAccountAsync_ThrowsArgumentException_WhenKrdsRejectsTheClaims(HttpStatusCode statusCode)
    {
        // Arrange
        handler.RespondWith(
            statusCode,
            """{"title":"Unprocessable Entity","status":422,"errors":{"email":["email must not be null or blank."]}}""");

        var service = CreateService();

        // Act & Assert
        var exception = await Should.ThrowAsync<ArgumentException>(() =>
            service.EnsureUserAccountAsync(OakfieldClaims(), TestContext.Current.CancellationToken));

        // Assert
        exception.ToString().ShouldNotContain(OakfieldSubject, Case.Sensitive);
    }

    [Fact]
    public async Task EnsureUserAccountAsync_ThrowsConflict_WhenKrdsReturns409()
    {
        // Arrange
        handler.RespondWith(
            HttpStatusCode.Conflict,
            """{"title":"Conflict","status":409,"detail":"The supplied email is already associated with a different account."}""");

        var service = CreateService();

        // Act & Assert
        await Should.ThrowAsync<ConflictException>(() =>
            service.EnsureUserAccountAsync(OakfieldClaims(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task EnsureUserAccountAsync_ThrowsServiceUnavailable_WhenKrdsReturns503()
    {
        // Arrange
        handler.RespondWith(
            HttpStatusCode.ServiceUnavailable,
            """{"message":"CPH associations are not yet available. The SQLite read model cache is still loading."}""");

        var service = CreateService();

        // Act & Assert
        await Should.ThrowAsync<ServiceUnavailableException>(() =>
            service.EnsureUserAccountAsync(OakfieldClaims(), TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task EnsureUserAccountAsync_DoesNotTranslateUpstreamAuthOrServerFailuresIntoClientErrors(
        HttpStatusCode statusCode)
    {
        // Arrange
        handler.RespondWith(statusCode, """{"status":0}""");

        var service = CreateService();

        // Act & Assert
        var exception = await Should.ThrowAsync<Exception>(() =>
            service.EnsureUserAccountAsync(OakfieldClaims(), TestContext.Current.CancellationToken));

        // Assert
        (exception is ArgumentException or ConflictException or ServiceUnavailableException
            or UnauthorizedAccessException).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task SearchHoldingsAsync_ThrowsValidationException_WhenPagingParametersAreInvalid(
        int page,
        int pageSize)
    {
        // Arrange
        var service = CreateService();
        var request = new HoldingSearchRequest(Page: page, PageSize: pageSize);

        // Act & Assert
        await Should.ThrowAsync<Exception>(() =>
            service.SearchHoldingsAsync(request, TestContext.Current.CancellationToken));

        // Assert
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public void KrdsApiOptions_DefaultsToSixtySecondTimeouts()
    {
        // Act
        var options = new KrdsApiOptions();

        // Assert
        options.GetHoldingDetailsTimeout.ShouldBe(60_000);
        options.SearchHoldingsTimeout.ShouldBe(60_000);
        options.GetUserAccountTimeout.ShouldBe(60_000);
        options.EnsureUserAccountTimeout.ShouldBe(60_000);
    }

    [Fact]
    public async Task GetHoldingAsync_UsesConfiguredTimeout()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldHolding);

        var options = new KrdsApiOptions
        {
            BaseUrl = Options.BaseUrl,
            ClientId = Options.ClientId,
            ClientSecret = Options.ClientSecret,
            GetHoldingDetailsTimeout = 45_000,
        };

        var service = CreateService(options);

        // Act
        var holding = await service.GetHoldingAsync("22", "001", "0001", TestContext.Current.CancellationToken);

        // Assert
        holding.ShouldNotBeNull();
    }

    [Fact]
    public async Task SearchHoldingsAsync_UsesConfiguredTimeout()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, PaginatedHoldingsResponse);

        var options = new KrdsApiOptions
        {
            BaseUrl = Options.BaseUrl,
            ClientId = Options.ClientId,
            ClientSecret = Options.ClientSecret,
            SearchHoldingsTimeout = 45_000,
        };

        var service = CreateService(options);

        // Act
        var response =
            await service.SearchHoldingsAsync(new HoldingSearchRequest(), TestContext.Current.CancellationToken);

        // Assert
        response.ShouldNotBeNull();
    }

    [Fact]
    public async Task GetUserAccountAsync_UsesConfiguredTimeout()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldUserAccount);

        var options = new KrdsApiOptions
        {
            BaseUrl = Options.BaseUrl,
            ClientId = Options.ClientId,
            ClientSecret = Options.ClientSecret,
            GetUserAccountTimeout = 45_000,
        };

        var service = CreateService(options);

        // Act
        var user = await service.GetUserAccountAsync(OakfieldSubject, TestContext.Current.CancellationToken);

        // Assert
        user.ShouldNotBeNull();
    }

    [Fact]
    public async Task EnsureUserAccountAsync_UsesConfiguredTimeout()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.OK, OakfieldUserAccount);

        var options = new KrdsApiOptions
        {
            BaseUrl = Options.BaseUrl,
            ClientId = Options.ClientId,
            ClientSecret = Options.ClientSecret,
            EnsureUserAccountTimeout = 45_000,
        };

        var service = CreateService(options);

        // Act
        var user = await service.EnsureUserAccountAsync(OakfieldClaims(), TestContext.Current.CancellationToken);

        // Assert
        user.ShouldNotBeNull();
    }

    [Fact]
    public async Task GetHoldingAsync_ThrowsCircuitBreakerOpenException_WhenCircuitBreakerIsOpen()
    {
        // Arrange
        var cbFactoryMock = new Mock<ICircuitBreakerStrategyFactory<KrdsClient>>();
        var cbStrategyMock = new Mock<ICircuitBreakerStrategy<KrdsClient>>();

        cbFactoryMock.Setup(f => f.BuildCircuitBreakerStrategy()).Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.WithCircuitKey("get-holding-from-krds")).Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.WithCancellationToken(It.IsAny<CancellationToken>()))
            .Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.WithAction(It.IsAny<Func<CancellationToken, Task<KrdsHolding>>>()))
            .Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.Execute<KrdsHolding>())
            .ThrowsAsync(new CircuitBreakerOpenException("Circuit is open"));

        var service = CreateService(cbStrategyFactory: cbFactoryMock.Object);

        // Act & Assert
        await Should.ThrowAsync<CircuitBreakerOpenException>(() =>
            service.GetHoldingAsync("22", "001", "0001", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SearchHoldingsAsync_ThrowsCircuitBreakerOpenException_WhenCircuitBreakerIsOpen()
    {
        // Arrange
        var cbFactoryMock = new Mock<ICircuitBreakerStrategyFactory<KrdsClient>>();
        var cbStrategyMock = new Mock<ICircuitBreakerStrategy<KrdsClient>>();

        cbFactoryMock.Setup(f => f.BuildCircuitBreakerStrategy()).Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.WithCircuitKey("search-holdings-from-krds")).Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.WithCancellationToken(It.IsAny<CancellationToken>()))
            .Returns(cbStrategyMock.Object);
        cbStrategyMock
            .Setup(s => s.WithAction(It.IsAny<Func<CancellationToken, Task<KrdsPaginatedResult<KrdsHolding>>>>()))
            .Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.Execute<KrdsPaginatedResult<KrdsHolding>>())
            .ThrowsAsync(new CircuitBreakerOpenException("Circuit is open"));

        var service = CreateService(cbStrategyFactory: cbFactoryMock.Object);

        // Act & Assert
        await Should.ThrowAsync<CircuitBreakerOpenException>(() =>
            service.SearchHoldingsAsync(new HoldingSearchRequest(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetUserAccountAsync_ThrowsCircuitBreakerOpenException_WhenCircuitBreakerIsOpen()
    {
        // Arrange
        var cbFactoryMock = new Mock<ICircuitBreakerStrategyFactory<KrdsClient>>();
        var cbStrategyMock = new Mock<ICircuitBreakerStrategy<KrdsClient>>();

        cbFactoryMock.Setup(f => f.BuildCircuitBreakerStrategy()).Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.WithCircuitKey("get-user-account-from-krds")).Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.WithCancellationToken(It.IsAny<CancellationToken>()))
            .Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.WithAction(It.IsAny<Func<CancellationToken, Task<KrdsUserAccount>>>()))
            .Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.Execute<KrdsUserAccount>())
            .ThrowsAsync(new CircuitBreakerOpenException("Circuit is open"));

        var service = CreateService(cbStrategyFactory: cbFactoryMock.Object);

        // Act & Assert
        await Should.ThrowAsync<CircuitBreakerOpenException>(() =>
            service.GetUserAccountAsync(OakfieldSubject, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task EnsureUserAccountAsync_ThrowsCircuitBreakerOpenException_WhenCircuitBreakerIsOpen()
    {
        // Arrange
        var cbFactoryMock = new Mock<ICircuitBreakerStrategyFactory<KrdsClient>>();
        var cbStrategyMock = new Mock<ICircuitBreakerStrategy<KrdsClient>>();

        cbFactoryMock.Setup(f => f.BuildCircuitBreakerStrategy()).Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.WithCircuitKey("ensure-user-account-in-krds")).Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.WithCancellationToken(It.IsAny<CancellationToken>()))
            .Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.WithAction(It.IsAny<Func<CancellationToken, Task<KrdsUserAccount>>>()))
            .Returns(cbStrategyMock.Object);
        cbStrategyMock.Setup(s => s.Execute<KrdsUserAccount>())
            .ThrowsAsync(new CircuitBreakerOpenException("Circuit is open"));

        var service = CreateService(cbStrategyFactory: cbFactoryMock.Object);

        // Act & Assert
        await Should.ThrowAsync<CircuitBreakerOpenException>(() =>
            service.EnsureUserAccountAsync(OakfieldClaims(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task
        EnsureUserAccountAsync_ThrowsCircuitBreakerOpenException_WhenConsecutiveFailuresTripCircuitBreaker()
    {
        // Arrange
        handler
            .RespondWith(HttpStatusCode.InternalServerError, "KRDS error")
            .RespondWith(HttpStatusCode.InternalServerError, "KRDS error");

        var options = new KrdsApiOptions
        {
            BaseUrl = Options.BaseUrl,
            ClientId = Options.ClientId,
            ClientSecret = Options.ClientSecret,
            CircuitBreakerConsecutiveFailureThreshold = 2,
            CircuitBreakerMinimumThroughput = 2,
            CircuitBreakerSamplingDuration = 30_000,
            CircuitBreakerDurationOfBreak = 30_000,
        };

        var service = CreateService(options);

        // Act & Assert
        await Should.ThrowAsync<RestResponseException>(() =>
            service.EnsureUserAccountAsync(OakfieldClaims(), TestContext.Current.CancellationToken));

        await Should.ThrowAsync<RestResponseException>(() =>
            service.EnsureUserAccountAsync(OakfieldClaims(), TestContext.Current.CancellationToken));

        await Should.ThrowAsync<CircuitBreakerOpenException>(() =>
            service.EnsureUserAccountAsync(OakfieldClaims(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetHoldingAsync_ThrowsCircuitBreakerOpenException_WhenConsecutiveFailuresTripCircuitBreaker()
    {
        // Arrange
        handler
            .RespondWith(HttpStatusCode.InternalServerError, "KRDS error")
            .RespondWith(HttpStatusCode.InternalServerError, "KRDS error");

        var options = new KrdsApiOptions
        {
            BaseUrl = Options.BaseUrl,
            ClientId = Options.ClientId,
            ClientSecret = Options.ClientSecret,
            CircuitBreakerConsecutiveFailureThreshold = 2,
            CircuitBreakerMinimumThroughput = 2,
            CircuitBreakerSamplingDuration = 30_000,
            CircuitBreakerDurationOfBreak = 30_000,
        };

        var service = CreateService(options);

        // Act & Assert
        await Should.ThrowAsync<RestResponseException>(() =>
            service.GetHoldingAsync("22", "001", "0001", TestContext.Current.CancellationToken));

        await Should.ThrowAsync<RestResponseException>(() =>
            service.GetHoldingAsync("22", "001", "0001", TestContext.Current.CancellationToken));

        await Should.ThrowAsync<CircuitBreakerOpenException>(() =>
            service.GetHoldingAsync("22", "001", "0001", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetUserAccountAsync_ThrowsCircuitBreakerOpenException_WhenConsecutiveFailuresTripCircuitBreaker()
    {
        // Arrange
        handler
            .RespondWith(HttpStatusCode.InternalServerError, "KRDS error")
            .RespondWith(HttpStatusCode.InternalServerError, "KRDS error");

        var options = new KrdsApiOptions
        {
            BaseUrl = Options.BaseUrl,
            ClientId = Options.ClientId,
            ClientSecret = Options.ClientSecret,
            CircuitBreakerConsecutiveFailureThreshold = 2,
            CircuitBreakerMinimumThroughput = 2,
            CircuitBreakerSamplingDuration = 30_000,
            CircuitBreakerDurationOfBreak = 30_000,
        };

        var service = CreateService(options);

        // Act & Assert
        await Should.ThrowAsync<RestResponseException>(() =>
            service.GetUserAccountAsync(OakfieldSubject, TestContext.Current.CancellationToken));

        await Should.ThrowAsync<RestResponseException>(() =>
            service.GetUserAccountAsync(OakfieldSubject, TestContext.Current.CancellationToken));

        await Should.ThrowAsync<CircuitBreakerOpenException>(() =>
            service.GetUserAccountAsync(OakfieldSubject, TestContext.Current.CancellationToken));
    }

    private static CreateUserRequest OakfieldClaims() => new()
    {
        Sub = OakfieldSubject,
        Email = "oakfield.farmer@oakhill-farms.co.uk",
        GivenName = "Oakfield",
        FamilyName = "Farmer",
    };

    private static KrdsApiOptions WithGatewayKey(string? gatewayApiKey = null) => new()
    {
        BaseUrl = Options.BaseUrl,
        ClientId = Options.ClientId,
        ClientSecret = Options.ClientSecret,
        GatewayApiKey = gatewayApiKey ?? TestGatewayKey,
    };

    private KrdsService CreateService(
        KrdsApiOptions? apiOptions = null,
        ICircuitBreakerStrategyFactory<KrdsClient>? cbStrategyFactory = null)
    {
        var options = apiOptions ?? Options;
        if (options.CircuitBreakerConsecutiveFailureThreshold is null && options.CircuitBreakerFailureRatio is null)
        {
            options = new KrdsApiOptions
            {
                BaseUrl = options.BaseUrl,
                ClientId = options.ClientId,
                ClientSecret = options.ClientSecret,
                GatewayApiKey = options.GatewayApiKey,
                GetHoldingDetailsTimeout = options.GetHoldingDetailsTimeout,
                SearchHoldingsTimeout = options.SearchHoldingsTimeout,
                GetUserAccountTimeout = options.GetUserAccountTimeout,
                EnsureUserAccountTimeout = options.EnsureUserAccountTimeout,
                CircuitBreakerConsecutiveFailureThreshold = 5,
                CircuitBreakerSamplingDuration = options.CircuitBreakerSamplingDuration,
                CircuitBreakerDurationOfBreak = options.CircuitBreakerDurationOfBreak,
                CircuitBreakerMinimumThroughput = options.CircuitBreakerMinimumThroughput,
            };
        }

        var provider = RestStrategyTestFactory.CreateServiceProvider(
            handler,
            services => services.AddSingleton(Microsoft.Extensions.Options.Options.Create(options)));

        var client = new KrdsClient(
            provider.GetRequiredService<IRestStrategyFactory<KrdsClient>>(),
            cbStrategyFactory ?? provider.GetRequiredService<ICircuitBreakerStrategyFactory<KrdsClient>>(),
            Microsoft.Extensions.Options.Options.Create(options),
            NullLogger<KrdsClient>.Instance);

        return new KrdsService(client, new HoldingSearchRequestValidator());
    }
}
