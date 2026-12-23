// <copyright file="CorrelationIdMiddlewareTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Correlation;

using System.Net;
using System.Text.Json;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Correlation;
using Defra.Livestock.Api.Endpoints.Health;
using Defra.Livestock.Api.Interfaces;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Services;
using Defra.Livestock.Api.Tests.Upstream;
using Defra.Livestock.Api.Validation;
using Defra.Livestock.Integrations.Krds;
using Defra.Livestock.Messaging.Correlation;
using Defra.Livestock.Sdk.Core.Exceptions;
using Defra.Livestock.Sdk.Strategies.Operations.Http.Rest.Client;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

public class CorrelationIdMiddlewareTests
{
    private const string CorrelationId = "corr-598";
    private const string TestClient = "krds-client";
    private static readonly string TestPassphrase = TestSecrets.Create();

    [Fact]
    public async Task Request_WithoutTheHeader_IsRejectedWith400BeforeReachingTheEndpoint()
    {
        // Arrange
        var reached = false;
        await using var app = await StartAppAsync(endpoints => endpoints.MapGet("/probe", () =>
        {
            reached = true;
            return "ok";
        }));

        // Act
        var response = await app.GetTestClient().GetAsync("/probe", TestContext.Current.CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        reached.ShouldBeFalse();
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        problem.RootElement.GetProperty("code").GetString().ShouldBe(CorrelationIdMiddleware.MissingHeaderCode);
        problem.RootElement.GetProperty("detail").GetString()!.ShouldContain(TraceHeaders.CdpRequestId, Case.Sensitive);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Request_WithABlankHeader_IsRejectedWith400(string value)
    {
        // Arrange
        await using var app = await StartAppAsync(endpoints => endpoints.MapGet("/probe", () => "ok"));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/probe");
        request.Headers.TryAddWithoutValidation(TraceHeaders.CdpRequestId, value);

        // Act
        var response = await app.GetTestClient().SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Request_WithMoreThanOneHeaderValue_IsRejectedWith400()
    {
        // Arrange
        await using var app = await StartAppAsync(endpoints => endpoints.MapGet("/probe", () => "ok"));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/probe");
        request.Headers.Add(TraceHeaders.CdpRequestId, ["first", "second"]);

        // Act
        var response = await app.GetTestClient().SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Request_WithTheHeader_ReachesTheEndpointWithTheContextSetAndEchoesTheHeader()
    {
        // Arrange
        string? seen = null;
        await using var app = await StartAppAsync(endpoints => endpoints.MapGet("/probe", () =>
        {
            seen = CorrelationIdContext.Value;
            return "ok";
        }));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/probe");
        request.Headers.Add(TraceHeaders.CdpRequestId, CorrelationId);

        // Act
        var response = await app.GetTestClient().SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        seen.ShouldBe(CorrelationId);
        response.Headers.GetValues(TraceHeaders.CdpRequestId).ShouldBe([CorrelationId]);
    }

    [Fact]
    public async Task ExemptEndpoint_DoesNotNeedTheHeader()
    {
        // Arrange
        await using var app = await StartAppAsync(endpoints => endpoints.MapGet("/exempt", () => "ok").WithoutCorrelationIdCheck());

        // Act
        var response = await app.GetTestClient().GetAsync("/exempt", TestContext.Current.CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task UnknownRoute_IsANotFoundRatherThanAMissingHeader()
    {
        // Arrange
        await using var app = await StartAppAsync(endpoints => endpoints.MapGet("/probe", () => "ok"));

        // Act
        var response = await app.GetTestClient().GetAsync("/unknown", TestContext.Current.CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task HealthEndpoints_AreExemptFromTheHeader()
    {
        // Arrange
        await using var app = await StartAppAsync(endpoints => endpoints.MapHealthEndpoints());

        // Act
        var endpoints = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText!.StartsWith("/health", StringComparison.Ordinal))
            .ToList();
        var response = await app.GetTestClient().GetAsync("/health", TestContext.Current.CancellationToken);

        // Assert
        endpoints.Count.ShouldBe(2);
        foreach (var endpoint in endpoints)
        {
            endpoint.Metadata.GetMetadata<IgnoreCorrelationIdCheck>().ShouldNotBeNull();
        }

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task InboundHeader_IsPropagatedToTheKrdsCall()
    {
        // Arrange
        var upstream = new StubHttpMessageHandler().RespondWith(HttpStatusCode.NotFound);
        await using var app = await StartAppAsync(
            endpoints => endpoints.MapGet("/probe", async (IKrdsService krds) =>
            {
                try
                {
                    await krds.GetHoldingAsync("22", "001", "0001");
                    return Results.Ok();
                }
                catch (NotFoundException)
                {
                    return Results.NotFound();
                }
            }),
            services =>
            {
                // Mirrors Program: the REST client is registered with the correlation header before the strategy factory.
                services.AddHttpClient<IRestHttpClient, RestHttpClient>()
                    .AddCorrelationIdHeader()
                    .ConfigurePrimaryHttpMessageHandler(() => upstream);
                services.AddKrdsClient();
                services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new KrdsApiOptions
                {
                    BaseUrl = "http://krds.test/",
                    ClientId = TestClient,
                    ClientSecret = TestPassphrase,
                    CircuitBreakerConsecutiveFailureThreshold = 5,
                }));
                services.AddSingleton<IValidator<HoldingSearchRequest>>(new HoldingSearchRequestValidator());
                services.AddScoped<IKrdsService, KrdsService>();
            });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/probe");
        request.Headers.Add(TraceHeaders.CdpRequestId, CorrelationId);

        // Act
        var response = await app.GetTestClient().SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var outbound = upstream.Requests.ShouldHaveSingleItem();
        outbound.Headers.GetValues(TraceHeaders.CdpRequestId).ShouldBe([CorrelationId]);
    }

    private static async Task<WebApplication> StartAppAsync(
        Action<WebApplication> mapEndpoints,
        Action<IServiceCollection>? configureServices = null)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddLogging();
        builder.Services.AddTransient<ILogger>(sp => sp.GetRequiredService<ILogger<CorrelationIdMiddlewareTests>>());
        builder.Services.AddHealthChecks();
        builder.Services.AddSingleton(Mock.Of<IHealthService>());
        builder.Services.AddCorrelationId();
        configureServices?.Invoke(builder.Services);
        var app = builder.Build();
        app.UseRouting();
        app.UseCorrelationId();
        mapEndpoints(app);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }
}
