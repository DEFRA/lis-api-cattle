// <copyright file="CadsClientTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using System.Net;
using System.Text.Json;
using Defra.Livestock.Api.Tests.Upstream;
using Defra.Livestock.Integrations.Cads;
using Defra.Livestock.Messaging.Contracts;
using Defra.Livestock.Sdk.Strategies.Exceptions;
using Defra.Livestock.Sdk.Strategies.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

public class CadsClientTests
{
    private readonly StubHttpMessageHandler handler = new();

    [Fact]
    public async Task NotifyDeathsAsync_PostsTheDeathsToTheDeathsResource()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.Accepted);
        var deaths = new DeathsRecorded
        {
            SubmissionId = Guid.NewGuid(),
            Cph = "20/202/2020",
            RecordedAt = DateTimeOffset.UtcNow,
            Deaths = [new RecordedDeath("UK123456100001", new DateOnly(2026, 11, 20))],
        };

        // Act
        await CreateClient().NotifyDeathsAsync(deaths, TestContext.Current.CancellationToken);

        // Assert
        var request = handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.ShouldBe("/cads/api/v1/deaths");
        request.Headers.Contains("x-api-key").ShouldBeFalse();
        using var body = JsonDocument.Parse(handler.RequestBodies.ShouldHaveSingleItem()!);
        body.RootElement.GetProperty("deaths")[0].GetProperty("dateOfDeath").GetString().ShouldBe("2026-11-20");
    }

    [Fact]
    public async Task NotifyMovesAsync_SendsTheGatewayApiKeyWhenConfigured()
    {
        // Arrange
        var gatewayApiKey = TestSecrets.Create();
        handler.RespondWith(HttpStatusCode.Accepted);

        // Act
        await CreateClient(gatewayApiKey).NotifyMovesAsync(Moves(), TestContext.Current.CancellationToken);

        // Assert
        handler.Requests.ShouldHaveSingleItem().Headers.GetValues("x-api-key").ShouldBe([gatewayApiKey]);
    }

    [Fact]
    public async Task NotifyMovesAsync_WhenCadsFails_Throws()
    {
        // Arrange
        handler.RespondWith(HttpStatusCode.InternalServerError, """{"error":"down"}""");

        // Act & Assert
        await Should.ThrowAsync<RestResponseException>(() =>
            CreateClient().NotifyMovesAsync(Moves(), TestContext.Current.CancellationToken));
    }

    private static MovesRecorded Moves() => new()
    {
        SubmissionId = Guid.NewGuid(),
        Cph = "10/081/1234",
        Direction = MovesRecorded.On,
        RecordedAt = DateTimeOffset.UtcNow,
        Moves = [new RecordedMove("UK123456100001", new DateOnly(2026, 11, 1))],
    };

    private CadsClient CreateClient(string? gatewayApiKey = null)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new CadsApiOptions
        {
            BaseUrl = "http://cads.test/cads/",
            ClientId = "cads-client",
            ClientSecret = TestSecrets.Create(),
            GatewayApiKey = gatewayApiKey,
            CircuitBreakerConsecutiveFailureThreshold = 5,
        });
        var provider = RestStrategyTestFactory.CreateServiceProvider(handler, services =>
        {
            services.AddSingleton(options);
            services.AddCadsClient();
        });

        return new CadsClient(
            provider.GetRequiredService<IRestStrategyFactory<CadsClient>>(),
            provider.GetRequiredService<ICircuitBreakerStrategyFactory<CadsClient>>(),
            options,
            NullLogger<CadsClient>.Instance);
    }
}
