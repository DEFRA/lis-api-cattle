// <copyright file="CorrelationIdHeaderHandlerTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Correlation;

using System.Net;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Correlation;
using Defra.Livestock.Api.Tests.Upstream;
using Defra.Livestock.Messaging.Correlation;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The correlation header on calls made outside an HTTP request, as a queue worker makes them (CADS, CTS).
/// </summary>
public sealed class CorrelationIdHeaderHandlerTests : IDisposable
{
    private const string ClientName = "upstream";
    private readonly StubHttpMessageHandler upstream = new();
    private readonly ServiceProvider services;

    public CorrelationIdHeaderHandlerTests()
    {
        var collection = new ServiceCollection();
        collection.AddCorrelationId();
        collection.AddHttpClient(ClientName, client => client.BaseAddress = new Uri("http://upstream.test/"))
            .AddCorrelationIdHeader()
            .ConfigurePrimaryHttpMessageHandler(() => upstream);
        services = collection.BuildServiceProvider();
    }

    public void Dispose()
    {
        CorrelationIdContext.Value = null;
        services.Dispose();
    }

    [Fact]
    public async Task CallOutsideARequest_CarriesTheCorrelationIdInContext()
    {
        // Arrange
        upstream.RespondWith(HttpStatusCode.OK);
        CorrelationIdContext.Value = "corr-worker";

        // Act
        await CreateClient().GetAsync("probe", TestContext.Current.CancellationToken);

        // Assert
        var outbound = upstream.Requests.ShouldHaveSingleItem();
        outbound.Headers.GetValues(TraceHeaders.CdpRequestId).ShouldBe(["corr-worker"]);
    }

    [Fact]
    public async Task CallWithNoCorrelationIdInContext_GoesWithoutTheHeader()
    {
        // Arrange
        upstream.RespondWith(HttpStatusCode.OK);
        CorrelationIdContext.Value = null;

        // Act
        await CreateClient().GetAsync("probe", TestContext.Current.CancellationToken);

        // Assert
        var outbound = upstream.Requests.ShouldHaveSingleItem();
        outbound.Headers.Contains(TraceHeaders.CdpRequestId).ShouldBeFalse();
    }

    [Fact]
    public async Task HeaderTheCallerSet_IsKept()
    {
        // Arrange
        upstream.RespondWith(HttpStatusCode.OK);
        CorrelationIdContext.Value = "corr-context";
        using var request = new HttpRequestMessage(HttpMethod.Get, "probe");
        request.Headers.Add(TraceHeaders.CdpRequestId, "corr-caller");

        // Act
        await CreateClient().SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        var outbound = upstream.Requests.ShouldHaveSingleItem();
        outbound.Headers.GetValues(TraceHeaders.CdpRequestId).ShouldBe(["corr-caller"]);
    }

    private HttpClient CreateClient() =>
        services.GetRequiredService<IHttpClientFactory>().CreateClient(ClientName);
}
