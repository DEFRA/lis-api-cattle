// <copyright file="EndpointListingTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Logging;

using Asp.Versioning;
using Defra.Livestock.Api.Authentication;
using Defra.Livestock.Api.Endpoints.Move;
using Defra.Livestock.Api.Logging;
using Defra.Livestock.Api.Tests.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

public class EndpointListingTests
{
    [Fact]
    public void Describe_ListsVersionedEndpointsWithTheVersionInTheRoute()
    {
        var app = CreateApp();
        app.MapMoveEndpoints();

        var endpoints = EndpointListing.Describe(((IEndpointRouteBuilder)app).DataSources);

        var move = Assert.Single(endpoints, e => e.Route == "/v1/moves");
        Assert.Equal("POST", move.Methods);
        Assert.Equal(OpenApiMetadata.CreateMoveBundleRoute.Name, move.Name);
        Assert.Equal(AuthPolicies.ServiceToService, move.Access);
        Assert.Equal(EndpointListing.PublicApi, move.OpenApi);
        Assert.DoesNotContain(endpoints, e => e.Route.Contains("{version", StringComparison.Ordinal));
    }

    [Fact]
    public void Describe_ListsUnversionedAnonymousEndpointsAsTheyAre_OrderedByRoute()
    {
        var app = CreateApp();
        app.MapGet("/zeta/", () => "z").ExcludeFromDescription();
        app.MapMethods("/alpha", ["GET", "HEAD"], () => "a").WithName("Alpha");

        var endpoints = EndpointListing.Describe(((IEndpointRouteBuilder)app).DataSources);

        Assert.Collection(
            endpoints,
            alpha =>
            {
                Assert.Equal("/alpha", alpha.Route);
                Assert.Equal("GET,HEAD", alpha.Methods);
                Assert.Equal("Alpha", alpha.Name);
                Assert.Equal(EndpointListing.Anonymous, alpha.Access);
                Assert.Equal(EndpointListing.InternalApi, alpha.OpenApi);
            },
            zeta =>
            {
                Assert.Equal("/zeta", zeta.Route);
                Assert.Null(zeta.Name);
                Assert.Equal(EndpointListing.NotInOpenApi, zeta.OpenApi);
            });
    }

    [Fact]
    public void Log_WritesTheCountThenOneLinePerEndpoint()
    {
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        EndpointSummary[] endpoints =
        [
            new("GET", "/health", null, EndpointListing.Anonymous, EndpointListing.PublicApi),
            new("POST", "/v1/moves", "CreateMoveBundle", AuthPolicies.ServiceToService, EndpointListing.PublicApi),
        ];

        EndpointListing.Log(logger.Object, endpoints);

        logger.Verify(
            l => l.Log(
                LogLevel.Information,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Exactly(3));
    }

    private static WebApplication CreateApp()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        return builder.Build();
    }
}
