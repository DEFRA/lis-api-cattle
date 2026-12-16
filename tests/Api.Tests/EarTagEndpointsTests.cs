// <copyright file="EarTagEndpointsTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Asp.Versioning;
using Defra.Livestock.Api.Endpoints.EarTag;
using Defra.Livestock.Api.Exceptions;
using Defra.Livestock.Api.Interfaces;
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

public class EarTagEndpointsTests
{
    private const string Tag = "UK123456700001";

    private readonly Mock<IEarTagService> earTagService = new();

    [Fact]
    public async Task GetEarTagsForHolding_JoinsTheCphAndPassesTheStatusFilter()
    {
        earTagService.Setup(s => s.GetForHoldingAsync("12/345/6789", "NEW", It.IsAny<CancellationToken>()))
            .ReturnsAsync([new EarTagSummaryResponse { Tag = Tag, Status = "NEW" }]);
        await using var app = await StartAppAsync();

        var response = await app.GetAuthenticatedTestClient()
            .GetAsync("/v1/holdings/12/345/6789/ear-tags?status=NEW", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var item = Assert.Single(json.RootElement.EnumerateArray());
        Assert.Equal(["status", "tag"], item.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(Tag, item.GetProperty("tag").GetString());
        Assert.Equal("NEW", item.GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetEarTagsForHolding_WithoutAStatus_PassesNull()
    {
        earTagService.Setup(s => s.GetForHoldingAsync("12/345/6789", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        await using var app = await StartAppAsync();

        var response = await app.GetAuthenticatedTestClient()
            .GetAsync("/v1/holdings/12/345/6789/ear-tags", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        earTagService.Verify(s => s.GetForHoldingAsync("12/345/6789", null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetEarTagsForHolding_WithAnUnknownStatus_Returns400()
    {
        earTagService.Setup(s => s.GetForHoldingAsync(It.IsAny<string>(), "lost", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ArgumentException("Unknown ear tag status 'lost'."));
        await using var app = await StartAppAsync();

        var response = await app.GetAuthenticatedTestClient()
            .GetAsync("/v1/holdings/12/345/6789/ear-tags?status=lost", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetEarTag_DecodesTheTag()
    {
        earTagService.Setup(s => s.GetAsync("UK 123456 700001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response("NEW"));
        await using var app = await StartAppAsync();

        var response = await app.GetAuthenticatedTestClient()
            .GetAsync("/v1/ear-tags/UK%20123456%20700001", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetEarTag_ForAnUnknownTag_Returns404()
    {
        earTagService.Setup(s => s.GetAsync(Tag, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new NotFoundException($"Ear tag '{Tag}' was not found."));
        await using var app = await StartAppAsync();

        var response = await app.GetAuthenticatedTestClient()
            .GetAsync($"/v1/ear-tags/{Tag}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task MarkEarTagUsed_PassesWhoChangedItAndReturnsTheTag()
    {
        earTagService.Setup(s => s.MarkUsedAsync(Tag, "keeper", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response("USED"));
        await using var app = await StartAppAsync();

        var response = await app.GetAuthenticatedTestClient().PostAsJsonAsync(
            $"/v1/ear-tags/{Tag}/use",
            new EarTagStatusChangeRequest { ChangedBy = "keeper" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<EarTagResponse>(TestContext.Current.CancellationToken);
        Assert.Equal("USED", result!.Status);
    }

    [Fact]
    public async Task CancelEarTag_PassesTheReason()
    {
        earTagService.Setup(s => s.CancelAsync(Tag, "Lost", "keeper", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response("CANCELLED"));
        await using var app = await StartAppAsync();

        var response = await app.GetAuthenticatedTestClient().PostAsJsonAsync(
            $"/v1/ear-tags/{Tag}/cancel",
            new EarTagStatusChangeRequest { ChangedBy = "keeper", Reason = "Lost" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        earTagService.Verify(s => s.CancelAsync(Tag, "Lost", "keeper", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CancelEarTag_WhenTheTagIsUsed_Returns409()
    {
        earTagService.Setup(s => s.CancelAsync(Tag, "Lost", "keeper", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ConflictException($"Ear tag '{Tag}' cannot be cancelled because its status is USED."));
        await using var app = await StartAppAsync();

        var response = await app.GetAuthenticatedTestClient().PostAsJsonAsync(
            $"/v1/ear-tags/{Tag}/cancel",
            new EarTagStatusChangeRequest { ChangedBy = "keeper", Reason = "Lost" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task ReinstateEarTag_PassesAnOptionalReason()
    {
        earTagService.Setup(s => s.ReinstateAsync(Tag, null, "officer", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response("NEW"));
        await using var app = await StartAppAsync();

        var response = await app.GetAuthenticatedTestClient().PostAsJsonAsync(
            $"/v1/ear-tags/{Tag}/reinstate",
            new EarTagStatusChangeRequest { ChangedBy = "officer" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task RecordEarTagDeath_PassesTheRequest()
    {
        earTagService.Setup(s => s.RecordDeathAsync(Tag, "Found dead", "keeper", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response("DEAD"));
        await using var app = await StartAppAsync();

        var response = await app.GetAuthenticatedTestClient().PostAsJsonAsync(
            $"/v1/ear-tags/{Tag}/death",
            new EarTagStatusChangeRequest { ChangedBy = "keeper", Reason = "Found dead" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<EarTagResponse>(TestContext.Current.CancellationToken);
        Assert.Equal("DEAD", result!.Status);
    }

    [Fact]
    public async Task ResurrectEarTag_WhenTheTagIsNotDead_Returns409()
    {
        earTagService.Setup(s => s.ResurrectAsync(Tag, null, "officer", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ConflictException($"Ear tag '{Tag}' cannot be resurrected because its status is USED."));
        await using var app = await StartAppAsync();

        var response = await app.GetAuthenticatedTestClient().PostAsJsonAsync(
            $"/v1/ear-tags/{Tag}/resurrect",
            new EarTagStatusChangeRequest { ChangedBy = "officer" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData("use")]
    [InlineData("cancel")]
    [InlineData("reinstate")]
    [InlineData("death")]
    [InlineData("resurrect")]
    public async Task StatusChanges_WithoutChangedBy_Return400WithoutCallingTheService(string action)
    {
        await using var app = await StartAppAsync();

        var response = await app.GetAuthenticatedTestClient().PostAsJsonAsync(
            $"/v1/ear-tags/{Tag}/{action}",
            new EarTagStatusChangeRequest { Reason = "Lost" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        earTagService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task StatusChanges_RequireAuthentication()
    {
        await using var app = await StartAppAsync();

        var response = await app.GetTestClient().PostAsJsonAsync(
            $"/v1/ear-tags/{Tag}/use",
            new EarTagStatusChangeRequest { ChangedBy = "keeper" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static EarTagResponse Response(string status) => new()
    {
        Tag = Tag,
        Cph = "12/345/6789",
        Status = status,
    };

    private async Task<WebApplication> StartAppAsync()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddLogging();
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.Services.AddSingleton<IValidator<EarTagStatusChangeRequest>, EarTagStatusChangeRequestValidator>();
        builder.Services.AddSingleton(earTagService.Object);
        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseTestServiceToServiceAuthentication();
        app.MapEarTagEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }
}
