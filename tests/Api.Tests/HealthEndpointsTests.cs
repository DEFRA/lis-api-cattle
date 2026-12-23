// <copyright file="HealthEndpointsTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using System.Net;
using System.Net.Http.Json;
using Defra.Livestock.Api.Endpoints.Health;
using Defra.Livestock.Api.Interfaces;
using Defra.Livestock.Api.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Moq;

public class HealthEndpointsTests
{
    [Fact]
    public void MapHealthEndpoints_MapsRoutesSuccessfully()
    {
        // Arrange
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddHealthChecks();
        var app = builder.Build();

        // Act
        var returned = app.MapHealthEndpoints();

        // Assert
        returned.ShouldNotBeNull();
    }

    [Fact]
    public async Task MapHealthEndpoints_DescribesRoutesForOpenApi()
    {
        // Arrange
        var mockHealthService = new Mock<IHealthService>();
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddHealthChecks();
        builder.Services.AddSingleton(mockHealthService.Object);
        var app = builder.Build();
        app.MapHealthEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        var endpoints = app.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>().Endpoints
            .OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
            .ToList();

        // Assert
        var healthEndpoint = endpoints.Single(e => e.RoutePattern.RawText == "/health");
        healthEndpoint.RoutePattern.RawText.ShouldBe("/health");
        (healthEndpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Http.Metadata.IEndpointSummaryMetadata>()?.Summary).ShouldBe(OpenApiMetadata.GetHealthRoute.Summary);
        (healthEndpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Http.Metadata.IEndpointDescriptionMetadata>()?.Description).ShouldBe(OpenApiMetadata.GetHealthRoute.Description);
        healthEndpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Http.Metadata.ITagsMetadata>()!.Tags.ShouldContain(OpenApiMetadata.Tag);

        var detailedEndpoint = endpoints.Single(e => e.RoutePattern.RawText == "/health/detailed");
        detailedEndpoint.RoutePattern.RawText.ShouldBe("/health/detailed");
        (detailedEndpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Http.Metadata.IEndpointSummaryMetadata>()?.Summary).ShouldBe(OpenApiMetadata.GetDetailedHealthRoute.Summary);
        (detailedEndpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Http.Metadata.IEndpointDescriptionMetadata>()?.Description).ShouldBe(OpenApiMetadata.GetDetailedHealthRoute.Description);
        detailedEndpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Http.Metadata.ITagsMetadata>()!.Tags.ShouldContain(OpenApiMetadata.Tag);
    }

    [Fact]
    public async Task GetHealth_WhenRunning_Returns200WithJsonResponse()
    {
        // Arrange
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddSingleton(Mock.Of<IHealthService>());
        builder.Services.AddHealthChecks();

        var app = builder.Build();
        app.MapHealthEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetTestClient();

        // Act
        var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result =
            await response.Content.ReadFromJsonAsync<HealthCheckResponse>(TestContext.Current.CancellationToken);
        result.ShouldNotBeNull();
        result.Status.ShouldBe(nameof(HealthStatus.Healthy));
        result.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(HealthStatus.Unhealthy)]
    [InlineData(HealthStatus.Degraded)]
    public async Task GetHealth_WhenDependencyCheckFails_StillReturns200(HealthStatus dependencyStatus)
    {
        // Arrange
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddSingleton(Mock.Of<IHealthService>());
        builder.Services.AddHealthChecks()
            .AddCheck("database", () => new HealthCheckResult(dependencyStatus, "Database is down."));

        var app = builder.Build();
        app.MapHealthEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetTestClient();

        // Act
        var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result =
            await response.Content.ReadFromJsonAsync<HealthCheckResponse>(TestContext.Current.CancellationToken);
        result.ShouldNotBeNull();
        result.Status.ShouldBe(nameof(HealthStatus.Healthy));
        result.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetDetailedHealth_WhenHealthy_Returns200()
    {
        // Arrange
        var mockHealthService = new Mock<IHealthService>();
        var healthResponse = new HealthCheckResponse(
            nameof(HealthStatus.Healthy),
            TimeSpan.FromMilliseconds(15),
            new Dictionary<string, ComponentHealthResult>
            {
                ["database"] = new(nameof(HealthStatus.Healthy), "DB Healthy"),
            });

        mockHealthService.Setup(s => s.CheckHealthAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(healthResponse);

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddHealthChecks();
        builder.Services.AddSingleton(mockHealthService.Object);

        var app = builder.Build();
        app.MapHealthEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetTestClient();

        // Act
        var response = await client.GetAsync("/health/detailed", TestContext.Current.CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result =
            await response.Content.ReadFromJsonAsync<HealthCheckResponse>(TestContext.Current.CancellationToken);
        result.ShouldNotBeNull();
        result.Status.ShouldBe(nameof(HealthStatus.Healthy));
    }

    [Fact]
    public async Task GetDetailedHealth_WhenUnhealthy_Returns503()
    {
        // Arrange
        var mockHealthService = new Mock<IHealthService>();
        var healthResponse = new HealthCheckResponse(
            nameof(HealthStatus.Unhealthy),
            TimeSpan.FromMilliseconds(15),
            new Dictionary<string, ComponentHealthResult>
            {
                ["database"] = new(nameof(HealthStatus.Unhealthy), "DB Unhealthy"),
            });

        mockHealthService.Setup(s => s.CheckHealthAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(healthResponse);

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddHealthChecks();
        builder.Services.AddSingleton(mockHealthService.Object);

        var app = builder.Build();
        app.MapHealthEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetTestClient();

        // Act
        var response = await client.GetAsync("/health/detailed", TestContext.Current.CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        var result =
            await response.Content.ReadFromJsonAsync<HealthCheckResponse>(TestContext.Current.CancellationToken);
        result.ShouldNotBeNull();
        result.Status.ShouldBe(nameof(HealthStatus.Unhealthy));
    }

    [Fact]
    public async Task GetDetailedHealth_WhenDegraded_Returns503()
    {
        // Arrange
        var mockHealthService = new Mock<IHealthService>();
        var healthResponse = new HealthCheckResponse(
            nameof(HealthStatus.Degraded),
            TimeSpan.FromMilliseconds(20),
            new Dictionary<string, ComponentHealthResult>
            {
                ["queue:move"] = new(nameof(HealthStatus.Degraded), "Its dead-letter queue holds messages"),
            });

        mockHealthService.Setup(s => s.CheckHealthAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(healthResponse);

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddHealthChecks();
        builder.Services.AddSingleton(mockHealthService.Object);

        var app = builder.Build();
        app.MapHealthEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        var client = app.GetTestClient();

        // Act
        var response = await client.GetAsync("/health/detailed", TestContext.Current.CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        var result =
            await response.Content.ReadFromJsonAsync<HealthCheckResponse>(TestContext.Current.CancellationToken);
        result.ShouldNotBeNull();
        result.Status.ShouldBe(HealthStatus.Degraded.ToString());
    }
}
