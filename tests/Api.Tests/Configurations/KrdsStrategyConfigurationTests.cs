// <copyright file="KrdsStrategyConfigurationTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Configurations;

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Defra.Livestock.Api.Tests.Upstream;
using Defra.Livestock.Integrations.Krds;
using Defra.Livestock.Sdk.Strategies.Exceptions;
using Defra.Livestock.Sdk.Strategies.Operations;
using Defra.Livestock.Sdk.Strategies.Operations.Http.Rest.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

public class KrdsStrategyConfigurationTests
{
    private const string KrdsTestClient = "krds-client";
    private static readonly string KrdsTestPassphrase = TestSecrets.Create();
    private static readonly string KrdsTestGatewayKey = TestSecrets.Create();

    [Fact]
    public void AddKrdsClient_ReturnsSameServiceCollectionInstance()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        var returned = services.AddKrdsClient();

        // Assert
        returned.ShouldBeSameAs(services);
    }

    [Fact]
    public void AddKrdsClient_RegistersRestAndCircuitBreakerStrategyFactories()
    {
        // Arrange
        var services = CreateServices(
            new KrdsApiOptions
            {
                BaseUrl = "http://krds.test/", ClientId = KrdsTestClient, ClientSecret = KrdsTestPassphrase,
            },
            new StubHttpMessageHandler());

        // Act
        services.AddKrdsClient();

        using var provider = services.BuildServiceProvider();

        // Assert
        provider.GetService<IRestStrategyFactory<KrdsClient>>().ShouldNotBeNull();
        provider.GetService<ICircuitBreakerStrategyFactory<KrdsClient>>().ShouldNotBeNull();
    }

    [Fact]
    public async Task AddKrdsClient_ConfiguresKrdsRestStrategyFactory_WithExpectedOptionsAndAuth()
    {
        // Arrange
        var handler = new StubHttpMessageHandler().RespondWith(HttpStatusCode.OK, """{"status":"ok"}""");

        var krdsOptions = new KrdsApiOptions
        {
            BaseUrl = "http://krds-api.test/",
            ClientId = KrdsTestClient,
            ClientSecret = KrdsTestPassphrase,
            GatewayApiKey = KrdsTestGatewayKey,
        };

        var services = CreateServices(krdsOptions, handler);

        services.AddKrdsClient();

        await using var provider = services.BuildServiceProvider();

        var factory = provider.GetRequiredService<IRestStrategyFactory<KrdsClient>>();

        var strategy = factory.BuildRestStrategy();

        // Act
        var result = await strategy
            .WithActionDescription("Test KRDS")
            .WithResourceUrl("api/v2/test")
            .WithCancellationToken(CancellationToken.None)
            .WithGet()
            .Execute<object>();

        // Assert
        result.ShouldNotBeNull();

        var request = handler.Requests.ShouldHaveSingleItem();

        request.RequestUri!.ToString().ShouldBe("http://krds-api.test/api/v2/test");

        var expectedAuth = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{KrdsTestClient}:{KrdsTestPassphrase}"));

        request.Headers.Authorization.ShouldBe(new AuthenticationHeaderValue("Basic", expectedAuth));
        request.Headers.TryGetValues("x-api-key", out var apiKeyValues).ShouldBeTrue();
        apiKeyValues.ShouldBe([KrdsTestGatewayKey]);
    }

    [Fact]
    public async Task AddKrdsClient_ConfiguresKrdsRestStrategyFactory_WithoutApiKey_WhenGatewayKeyIsEmpty()
    {
        // Arrange
        var handler = new StubHttpMessageHandler().RespondWith(HttpStatusCode.OK, """{"status":"ok"}""");

        var krdsOptions = new KrdsApiOptions
        {
            BaseUrl = "http://krds-api.test/",
            ClientId = KrdsTestClient,
            ClientSecret = KrdsTestPassphrase,
            GatewayApiKey = string.Empty,
        };

        var services = CreateServices(krdsOptions, handler);

        services.AddKrdsClient();

        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IRestStrategyFactory<KrdsClient>>();

        var strategy = factory.BuildRestStrategy();

        // Act
        await strategy
            .WithActionDescription("Test KRDS without API key")
            .WithResourceUrl("api/v2/test")
            .WithCancellationToken(CancellationToken.None)
            .WithGet()
            .Execute<object>();

        // Assert
        var request = handler.Requests.ShouldHaveSingleItem();

        request.Headers.Contains("x-api-key").ShouldBeFalse();
    }

    [Fact]
    public void AddKrdsClient_ConfiguresCircuitBreakerFactory_WithThresholds()
    {
        // Arrange
        var krdsOptions = new KrdsApiOptions
        {
            BaseUrl = "http://krds.test/",
            ClientId = KrdsTestClient,
            ClientSecret = KrdsTestPassphrase,
            CircuitBreakerSamplingDuration = 25_000,
            CircuitBreakerDurationOfBreak = 20_000,
            CircuitBreakerMinimumThroughput = 8,
            CircuitBreakerConsecutiveFailureThreshold = 4,
            CircuitBreakerFailureRatio = 0.6,
        };

        var services = CreateServices(krdsOptions, new StubHttpMessageHandler());

        services.AddKrdsClient();

        using var provider = services.BuildServiceProvider();

        var krdsCbFactory = provider.GetRequiredService<ICircuitBreakerStrategyFactory<KrdsClient>>();

        // Act
        var krdsCbStrategy = krdsCbFactory.BuildCircuitBreakerStrategy();

        // Assert
        krdsCbStrategy.ShouldNotBeNull();
    }

    [Fact]
    public void AddKrdsClient_ConfiguresCircuitBreakerFactory_WhenThresholdsAreZeroOrNull()
    {
        // Arrange
        var krdsOptions = new KrdsApiOptions
        {
            BaseUrl = "http://krds.test/",
            ClientId = KrdsTestClient,
            ClientSecret = KrdsTestPassphrase,
            CircuitBreakerConsecutiveFailureThreshold = null,
            CircuitBreakerFailureRatio = null,
            CircuitBreakerSamplingDuration = -1,
            CircuitBreakerMinimumThroughput = -1,
        };

        var services = CreateServices(krdsOptions, new StubHttpMessageHandler());

        services.AddKrdsClient();

        using var provider = services.BuildServiceProvider();

        var krdsCbFactory = provider.GetRequiredService<ICircuitBreakerStrategyFactory<KrdsClient>>();

        // Act
        var krdsCbStrategy = krdsCbFactory.BuildCircuitBreakerStrategy();

        // Assert
        krdsCbStrategy.ShouldNotBeNull();
    }

    [Fact]
    public async Task AddKrdsClient_OpensCircuitAfterConsecutiveFailure_WithoutRatioSettings()
    {
        // Arrange
        var krdsOptions = new KrdsApiOptions
        {
            BaseUrl = "http://krds.test/",
            ClientId = KrdsTestClient,
            ClientSecret = KrdsTestPassphrase,
            CircuitBreakerConsecutiveFailureThreshold = 1,
        };

        var handler = new StubHttpMessageHandler()
            .RespondWith(HttpStatusCode.InternalServerError, "KRDS error");

        var services = CreateServices(krdsOptions, handler);

        services.AddKrdsClient();

        await using var provider = services.BuildServiceProvider();

        // Act & Assert
        await AssertCircuitOpensAfterFailures(
            provider.GetRequiredService<ICircuitBreakerStrategyFactory<KrdsClient>>(),
            provider.GetRequiredService<IRestStrategyFactory<KrdsClient>>(),
            "krds-consecutive-failure",
            1);
    }

    [Fact]
    public async Task AddKrdsClient_OpensCircuitAfterRatioFailures_WhenSamplingSettingsAreConfigured()
    {
        // Arrange
        var krdsOptions = new KrdsApiOptions
        {
            BaseUrl = "http://krds.test/",
            ClientId = KrdsTestClient,
            ClientSecret = KrdsTestPassphrase,
            CircuitBreakerFailureRatio = 0.5,
            CircuitBreakerSamplingDuration = 30_000,
            CircuitBreakerMinimumThroughput = 2,
        };

        var handler = new StubHttpMessageHandler()
            .RespondWith(HttpStatusCode.InternalServerError, "KRDS error")
            .RespondWith(HttpStatusCode.InternalServerError, "KRDS error");

        var services = CreateServices(krdsOptions, handler);

        services.AddKrdsClient();

        await using var provider = services.BuildServiceProvider();

        // Act & Assert
        await AssertCircuitOpensAfterFailures(
            provider.GetRequiredService<ICircuitBreakerStrategyFactory<KrdsClient>>(),
            provider.GetRequiredService<IRestStrategyFactory<KrdsClient>>(),
            "krds-ratio-failure",
            2);
    }

    private static async Task AssertCircuitOpensAfterFailures<TService>(
        ICircuitBreakerStrategyFactory<TService> circuitBreakerFactory,
        IRestStrategyFactory<TService> restStrategyFactory,
        string circuitKey,
        int failuresBeforeOpen)
        where TService : class
    {
        var strategy = circuitBreakerFactory.BuildCircuitBreakerStrategy();

        // ReSharper disable once MoveLocalFunctionAfterJumpStatement
        async Task<object> Fail(CancellationToken cancellationToken) => await restStrategyFactory
            .BuildRestStrategy()
            .WithCancellationToken(cancellationToken)
            .WithActionDescription("Test circuit breaker")
            .WithResourceUrl("failure")
            .WithGet()
            .Execute<object>();

        for (var i = 0; i < failuresBeforeOpen; i++)
        {
            await Should.ThrowAsync<RestResponseException>(() => strategy
                .WithCircuitKey(circuitKey)
                .WithCancellationToken(CancellationToken.None)
                .WithAction(Fail)
                .Execute<object>());
        }

        await Should.ThrowAsync<CircuitBreakerOpenException>(() => strategy
            .WithCircuitKey(circuitKey)
            .WithCancellationToken(CancellationToken.None)
            .WithAction(Fail)
            .Execute<object>());
    }

    private static ServiceCollection CreateServices(
        KrdsApiOptions krdsOptions,
        StubHttpMessageHandler handler)
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddTransient<IRestHttpClient>(_ =>
            new RestHttpClient(new HttpClient(handler), NullLogger<RestHttpClient>.Instance));
        services.AddSingleton(Options.Create(krdsOptions));

        return services;
    }
}
