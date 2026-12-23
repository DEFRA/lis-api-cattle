// <copyright file="HoldingEndpointsTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Asp.Versioning;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Endpoints.Cattle;
using Defra.Livestock.Api.Endpoints.Holding;
using Defra.Livestock.Api.Exceptions;
using Defra.Livestock.Api.Interfaces;
using Defra.Livestock.Api.Models;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Models.Responses;
using Defra.Livestock.Api.Tests.Authentication;
using Defra.Livestock.Api.Validation;
using Defra.Livestock.Sdk.Core.Exceptions;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;

public class HoldingEndpointsTests
{
    [Theory]
    [InlineData("/holdings/12-345-6789/cattle")]
    [InlineData("/v2/holdings/12-345-6789/cattle")]
    public async Task GetCattleForHolding_WithoutSupportedVersion_Returns404(string requestUri)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddSingleton(Mock.Of<ICattleService>());
        var app = builder.Build();
        app.UseTestServiceToServiceAuthentication();
        app.MapHoldingEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var response = await app.GetAuthenticatedTestClient().GetAsync(requestUri, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public void MapHoldingEndpoints_MapsGroupAndRouteSuccessfully()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        var app = builder.Build();
        app.UseTestServiceToServiceAuthentication();

        var returned = app.MapHoldingEndpoints();

        returned.ShouldNotBeNull();
    }

    [Fact]
    public async Task GetCattleForHolding_WithSlashSeparatedCph_MatchesRouteAndReturns200()
    {
        var mockService = new Mock<ICattleService>();
        var cph = "12/345/6789";
        var expected = new List<CattleResponse>
        {
            new() { EarTag = "UK123456700001", Status = Statuses.Submitted },
        };

        mockService.Setup(s => s.GetCattleForHoldingAsync(cph, It.IsAny<CattleFilter>(), It.IsAny<CancellationToken>()))
                   .ReturnsAsync(expected);

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddSingleton(mockService.Object);
        var app = builder.Build();
        app.UseTestServiceToServiceAuthentication();
        app.MapHoldingEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetAuthenticatedTestClient();
        var response = await client.GetAsync($"/v1/holdings/{cph}/cattle", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<List<CattleResponse>>(TestContext.Current.CancellationToken);
        result.ShouldNotBeNull();
        result.ShouldHaveSingleItem();
        result[0].EarTag.ShouldBe("UK123456700001");
    }

    [Fact]
    public async Task GetCattleForHolding_WithSingleSegmentCph_MatchesRouteAndReturns200()
    {
        var mockService = new Mock<ICattleService>();
        var cph = "12-345-6789";
        var expected = new List<CattleResponse>
        {
            new() { EarTag = "UK123456700001", Status = Statuses.Submitted },
        };

        mockService.Setup(s => s.GetCattleForHoldingAsync(cph, It.IsAny<CattleFilter>(), It.IsAny<CancellationToken>()))
                   .ReturnsAsync(expected);

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddSingleton(mockService.Object);
        var app = builder.Build();
        app.UseTestServiceToServiceAuthentication();
        app.MapHoldingEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetAuthenticatedTestClient();
        var response = await client.GetAsync($"/v1/holdings/{cph}/cattle", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<List<CattleResponse>>(TestContext.Current.CancellationToken);
        result.ShouldNotBeNull();
        result.ShouldHaveSingleItem();
        result[0].EarTag.ShouldBe("UK123456700001");
    }

    [Fact]
    public async Task GetCattleForHolding_BindsSearchFiltersFromQueryString()
    {
        var mockService = new Mock<ICattleService>();
        var cph = "22/001/0001";
        CattleFilter? capturedFilter = null;

        mockService.Setup(s => s.GetCattleForHoldingAsync(cph, It.IsAny<CattleFilter>(), It.IsAny<CancellationToken>()))
                   .Callback<string, CattleFilter?, CancellationToken>((_, filter, _) => capturedFilter = filter)
                   .ReturnsAsync([]);

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddSingleton(mockService.Object);
        var app = builder.Build();
        app.UseTestServiceToServiceAuthentication();
        app.MapHoldingEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetAuthenticatedTestClient();
        var response = await client.GetAsync($"/v1/holdings/{cph}/cattle?earTag=UK2000&breed=AA&sex=female", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        capturedFilter.ShouldNotBeNull();
        capturedFilter.EarTag.ShouldBe("UK2000");
        capturedFilter.Breed.ShouldBe("AA");
        capturedFilter.Sex.ShouldBe("female");
    }

    [Fact]
    public async Task GetHolding_MatchesRouteAndReturnsHoldingDetails()
    {
        var mockKrds = new Mock<IKrdsService>();
        var expected = new HoldingDetailedResponse
        {
            Cph = "22/001/0001",
            Name = "Oakfield Farm",
            HoldingType = "AH",
            Address = ["Oakfield Farm", "Church Lane", "Shrewsbury", "SY4 1AB"],
            KeeperName = "Oakfield Farmer",
            HerdMarks =
            [
                new HoldingMarkResponse
                {
                    Mark = "UK 324537",
                    StartDate = DateTimeOffset.Parse("2010-04-01T00:00:00Z", CultureInfo.InvariantCulture),
                    Species = ["Cattle"],
                },
            ],
            AllowedSpecies = ["Cattle"],
            Associations =
            [
                new HoldingAssociationResponse
                {
                    Name = "Oakfield Farmer",
                    Roles = [new HoldingRoleResponse { Code = "Keeper", Species = ["Cattle"] }],
                },
            ],
        };

        mockKrds.Setup(s => s.GetHoldingAsync("22", "001", "0001", It.IsAny<CancellationToken>()))
                .ReturnsAsync(expected);

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddSingleton(mockKrds.Object);
        var app = builder.Build();
        app.UseTestServiceToServiceAuthentication();
        app.MapHoldingEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetAuthenticatedTestClient();
        var response = await client.GetAsync("/v1/holdings/22/001/0001", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<HoldingDetailedResponse>(TestContext.Current.CancellationToken);
        result.ShouldNotBeNull();
        result.Cph.ShouldBe("22/001/0001");
        result.Name.ShouldBe("Oakfield Farm");
        result.KeeperName.ShouldBe("Oakfield Farmer");
        result.HerdMarks.ShouldHaveSingleItem();
        result.HerdMarks[0].Mark.ShouldBe("UK 324537");
        result.Associations.ShouldHaveSingleItem();
        result.Associations[0].Name.ShouldBe("Oakfield Farmer");
        result.Associations[0].Roles.ShouldHaveSingleItem();
        result.Associations[0].Roles[0].Code.ShouldBe("Keeper");
    }

    [Fact]
    public async Task SearchHoldings_WithValidParameters_Returns200AndPaginatedHoldings()
    {
        var mockKrds = new Mock<IKrdsService>();
        var expected = new PaginatedResponse<HoldingResponse>
        {
            Count = 1,
            TotalCount = 1,
            Page = 1,
            PageSize = 10,
            TotalPages = 1,
            HasNextPage = false,
            HasPreviousPage = false,
            Items =
            [
                new HoldingResponse
                {
                    Cph = "22/001/0001",
                    Name = "Oakfield Farm",
                    HoldingType = "AH",
                    KeeperName = "Oakfield Farmer",
                },
            ],
        };

        mockKrds.Setup(s => s.SearchHoldingsAsync(It.Is<HoldingSearchRequest>(r => r.Search == "Oakfield" && r.Page == 1 && r.PageSize == 10 && r.Sort == "asc" && r.Order == "name"), It.IsAny<CancellationToken>()))
                .ReturnsAsync(expected);

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddSingleton<IValidator<HoldingSearchRequest>>(new HoldingSearchRequestValidator());
        builder.Services.AddSingleton(mockKrds.Object);
        var app = builder.Build();
        app.UseTestServiceToServiceAuthentication();
        app.MapHoldingEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetAuthenticatedTestClient();
        var response = await client.GetAsync("/v1/holdings?search=Oakfield&page=1&pageSize=10&sort=asc&order=name", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<PaginatedResponse<HoldingResponse>>(TestContext.Current.CancellationToken);
        result.ShouldNotBeNull();
        result.TotalCount.ShouldBe(1);
        result.Items.ShouldHaveSingleItem();
        result.Items[0].Cph.ShouldBe("22/001/0001");
    }

    [Theory]
    [InlineData("page=0", "Page")]
    [InlineData("pageSize=0", "PageSize")]
    [InlineData("pageSize=101", "PageSize")]
    [InlineData("sort=invalid", "Sort")]
    [InlineData("order=invalid", "Order")]
    public async Task SearchHoldings_WithInvalidParameters_ReturnsValidationProblem400(string queryString, string expectedErrorField)
    {
        var mockKrds = new Mock<IKrdsService>();

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddSingleton<IValidator<HoldingSearchRequest>>(new HoldingSearchRequestValidator());
        builder.Services.AddSingleton(mockKrds.Object);
        var app = builder.Build();
        app.UseTestServiceToServiceAuthentication();
        app.MapHoldingEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetAuthenticatedTestClient();
        var response = await client.GetAsync($"/v1/holdings?{queryString}", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldContain(expectedErrorField, Case.Insensitive);
        mockKrds.Verify(s => s.SearchHoldingsAsync(It.IsAny<HoldingSearchRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetHolding_ReturnsProblemDetails404_WhenHoldingIsUnknown()
    {
        var mockKrds = new Mock<IKrdsService>();
        mockKrds.Setup(s => s.GetHoldingAsync("22", "050", "0050", It.IsAny<CancellationToken>()))
                .ThrowsAsync(new NotFoundException("Holding '22/050/0050' was not found."));

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddLogging();
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.Services.AddSingleton(mockKrds.Object);
        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseTestServiceToServiceAuthentication();
        app.MapHoldingEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetAuthenticatedTestClient();
        var response = await client.GetAsync("/v1/holdings/22/050/0050", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldContain("22/050/0050", Case.Sensitive);
    }

    [Fact]
    public async Task GetCattleDetails_MatchesRouteAndReturnsAnimalDetails()
    {
        var mockService = new Mock<ICattleService>();
        var expected = new CattleDetailsResponse
        {
            EarTag = "UK200000000001",
            Species = "Cattle",
            Sex = "Male",
            DateBirth = new DateOnly(2023, 2, 1),
            DateRegistered = new DateOnly(2023, 2, 5),
            DateOnCph = new DateOnly(2023, 2, 1),
            Breed = "Aberdeen Angus",
            BreedCode = "AA",
            BreedName = "Aberdeen Angus",
            State = "Alive",
            RestrictionStatus = "None",
            DamType = "genetic",
            GeneticDamEarTag = "UK200000000098",
            SireEarTag = "UK200000000099",
            CurrentLocation = new CattleLocationResponse
            {
                Identifier = "22/001/0001",
                FullIdentifier = "AH-22/001/0001",
                Name = "Current Farm",
                PremisesType = "AH",
            },
            RegisteredLocation = new CattleLocationResponse
            {
                Identifier = "22/002/0002",
                FullIdentifier = "AH-22/002/0002",
                Name = "Birth Farm",
                PremisesType = "AH",
            },
            DeathLocation = new CattleLocationResponse
            {
                Identifier = "22/003/0003",
                FullIdentifier = "AH-22/003/0003",
                Name = "Abattoir",
                PremisesType = "AB",
            },
        };

        mockService.Setup(s => s.GetCattleDetailsAsync("UK200000000001", It.IsAny<CancellationToken>()))
                   .ReturnsAsync(expected);

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddSingleton(mockService.Object);
        var app = builder.Build();
        app.UseTestServiceToServiceAuthentication();
        app.MapCattleEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetAuthenticatedTestClient();
        var response = await client.GetAsync("/v1/cattle/UK200000000001", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<CattleDetailsResponse>(TestContext.Current.CancellationToken);
        result.ShouldNotBeNull();
        result.EarTag.ShouldBe("UK200000000001");
        result.BreedCode.ShouldBe("AA");
        result.State.ShouldBe("Alive");
        result.DamType.ShouldBe("genetic");
        result.GeneticDamEarTag.ShouldBe("UK200000000098");
        result.SireEarTag.ShouldBe("UK200000000099");
        result.CurrentLocation.ShouldNotBeNull();
        result.CurrentLocation.Identifier.ShouldBe("22/001/0001");
        result.CurrentLocation.FullIdentifier.ShouldBe("AH-22/001/0001");
        result.RegisteredLocation.ShouldNotBeNull();
        result.RegisteredLocation.Identifier.ShouldBe("22/002/0002");
        result.DeathLocation.ShouldNotBeNull();
        result.DeathLocation.Identifier.ShouldBe("22/003/0003");
    }

    [Fact]
    public async Task GetCattleDetails_DecodesTheEarTagBeforeCallingTheService()
    {
        var mockService = new Mock<ICattleService>();
        mockService.Setup(s => s.GetCattleDetailsAsync("UK2 0000 00001", It.IsAny<CancellationToken>()))
                   .ReturnsAsync(new CattleDetailsResponse { EarTag = "UK2 0000 00001" });

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddSingleton(mockService.Object);
        var app = builder.Build();
        app.UseTestServiceToServiceAuthentication();
        app.MapCattleEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetAuthenticatedTestClient();
        var response = await client.GetAsync("/v1/cattle/UK2%200000%2000001", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        mockService.Verify(s => s.GetCattleDetailsAsync("UK2 0000 00001", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetCattleDetails_ReturnsProblemDetails404_WhenTheAnimalIsUnknown()
    {
        var mockService = new Mock<ICattleService>();
        mockService.Setup(s => s.GetCattleDetailsAsync("UK999999999999", It.IsAny<CancellationToken>()))
                   .ThrowsAsync(new NotFoundException("Animal 'UK999999999999' was not found."));

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddLogging();
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.Services.AddSingleton(mockService.Object);
        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseTestServiceToServiceAuthentication();
        app.MapCattleEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetAuthenticatedTestClient();
        var response = await client.GetAsync("/v1/cattle/UK999999999999", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldContain("UK999999999999", Case.Sensitive);
    }

    [Fact]
    public async Task GetBundlesForHolding_WithSingleSegmentCph_MatchesRouteAndReturns200()
    {
        var mockService = new Mock<ICattleService>();
        var cph = "12-345-6789";
        var expected = new List<BundleResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                ClientReference = "ref1",
                CountyParishHolding = cph,
                SubmittedBy = "user1",
                Status = Statuses.Pending,
                CreatedAt = DateTimeOffset.UtcNow,
                Animals = [],
            },
        };

        mockService.Setup(s => s.GetBundlesForHoldingAsync(cph))
                   .ReturnsAsync(expected);

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddSingleton(mockService.Object);
        var app = builder.Build();
        app.UseTestServiceToServiceAuthentication();
        app.MapHoldingEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetAuthenticatedTestClient();
        var response = await client.GetAsync($"/v1/holdings/{cph}/bundles", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<List<BundleResponse>>(TestContext.Current.CancellationToken);
        result.ShouldNotBeNull();
        result.ShouldHaveSingleItem();
        result[0].ClientReference.ShouldBe("ref1");
    }

    [Fact]
    public async Task GetBundlesForHolding_WithSlashSeparatedCph_MatchesRouteAndReturns200()
    {
        var mockService = new Mock<ICattleService>();
        var cph = "12/345/6789";
        var expected = new List<BundleResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                ClientReference = "ref1",
                CountyParishHolding = cph,
                SubmittedBy = "user1",
                Status = Statuses.Pending,
                CreatedAt = DateTimeOffset.UtcNow,
                Animals = [],
            },
        };

        mockService.Setup(s => s.GetBundlesForHoldingAsync(cph))
                   .ReturnsAsync(expected);

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddSingleton(mockService.Object);
        var app = builder.Build();
        app.UseTestServiceToServiceAuthentication();
        app.MapHoldingEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetAuthenticatedTestClient();
        var response = await client.GetAsync($"/v1/holdings/{cph}/bundles", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<List<BundleResponse>>(TestContext.Current.CancellationToken);
        result.ShouldNotBeNull();
        result.ShouldHaveSingleItem();
        result[0].ClientReference.ShouldBe("ref1");
    }

    [Fact]
    public async Task GetCattleForHolding_CallsServiceAndReturnsResults()
    {
        var mockService = new Mock<ICattleService>();
        var cph = "12/345/6789";
        var expected = new List<CattleResponse>
        {
            new() { EarTag = "UK123456700001", Status = Statuses.Submitted },
        };

        mockService.Setup(s => s.GetCattleForHoldingAsync(cph, It.IsAny<CattleFilter>(), It.IsAny<CancellationToken>()))
                   .ReturnsAsync(expected);

        var result = await mockService.Object.GetCattleForHoldingAsync(cph, null, CancellationToken.None);

        result.ShouldNotBeNull();
        result.ShouldHaveSingleItem();
        result.First().EarTag.ShouldBe("UK123456700001");
    }

    [Fact]
    public async Task GetBundlesForHolding_CallsServiceAndReturnsResults()
    {
        var mockService = new Mock<ICattleService>();
        var cph = "12/345/6789";
        var expected = new List<BundleResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                ClientReference = "ref1",
                CountyParishHolding = cph,
                SubmittedBy = "user1",
                Status = Statuses.Pending,
                CreatedAt = DateTimeOffset.UtcNow,
                Animals =
                [
                    new BundleAnimalResponse
                    {
                        Id = 1,
                        EarTag = "UK123456700001",
                        Status = Statuses.Pending,
                        Errors =
                        [
                            new BundleAnimalErrorResponse
                            {
                                ErrorCode = "ERR01",
                                ErrorText = "Test Error",
                            },
                        ],
                    },
                ],
            },
        };

        mockService.Setup(s => s.GetBundlesForHoldingAsync(cph))
                   .ReturnsAsync(expected);

        var result = await mockService.Object.GetBundlesForHoldingAsync(cph);

        result.ShouldNotBeNull();
        result.ShouldHaveSingleItem();
        var bundle = result.First();
        bundle.ClientReference.ShouldBe("ref1");
        bundle.Animals.ShouldHaveSingleItem();
        bundle.Animals[0].Errors.ShouldHaveSingleItem();
        bundle.Animals[0].Errors[0].ErrorCode.ShouldBe("ERR01");
    }
}
