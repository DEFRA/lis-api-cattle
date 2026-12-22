// <copyright file="LuisClientTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Luis;

using System.Net;
using Defra.Livestock.Api.Tests.Upstream;
using Defra.Livestock.Integrations.Luis;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

public class LuisClientTests
{
    private const string Jwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJsaXMifQ.c2lnbmF0dXJl";

    private readonly StubHttpMessageHandler handler = new();

    [Fact]
    public async Task ExportAsync_RequestsATokenWithTheConfiguredFields_ThenExportsWithItAsABearerToken()
    {
        handler.RespondWith(HttpStatusCode.OK, $$"""{"token":"{{Jwt}}"}""").RespondWith(HttpStatusCode.OK, LuisSamples.PageJson);

        var page = await Client().ExportAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.Requests[0].Method);
        Assert.Equal("https://luis.example/Api/1.0/RequestToken", handler.Requests[0].RequestUri!.ToString());
        Assert.Equal("""{"UserId":"lis-user","Password":"secret","CallerId":"LIS"}""", handler.RequestBodies[0]);
        Assert.Equal(HttpMethod.Get, handler.Requests[1].Method);
        Assert.Equal("https://luis.example/Hsa/1.0/Export", handler.Requests[1].RequestUri!.ToString());
        Assert.Equal($"Bearer {Jwt}", handler.Requests[1].Headers.Authorization!.ToString());
        Assert.Equal(2, page.Tags!.Count);
        Assert.Equal(2, page.Records);
        Assert.False(page.Further);
        Assert.Equal("UK240001304599", page.Tags[0].Tag!.PrintedTag);
        Assert.Equal("Flag", page.Tags[0].ApprovedTag!.TagClassName);
    }

    [Fact]
    public async Task ExportAsync_KeepsTheTokenForTheNextPage()
    {
        handler.RespondWith(HttpStatusCode.OK, Jwt)
            .RespondWith(HttpStatusCode.OK, LuisSamples.PageJson)
            .RespondWith(HttpStatusCode.OK, LuisSamples.PageJson);
        var client = Client();

        await client.ExportAsync(TestContext.Current.CancellationToken);
        await client.ExportAsync(TestContext.Current.CancellationToken);

        Assert.Single(handler.Requests, r => r.RequestUri!.AbsolutePath.EndsWith("/RequestToken", StringComparison.Ordinal));
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task ExportAsync_WhenAKeptTokenIsRefused_RequestsANewOneAndTriesOnceMore()
    {
        handler.RespondWith(HttpStatusCode.OK, "old-token")
            .RespondWith(HttpStatusCode.OK, LuisSamples.PageJson)
            .RespondWith(HttpStatusCode.Unauthorized)
            .RespondWith(HttpStatusCode.OK, "new-token")
            .RespondWith(HttpStatusCode.OK, LuisSamples.PageJson);
        var client = Client();
        await client.ExportAsync(TestContext.Current.CancellationToken);

        var page = await client.ExportAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, page.Tags!.Count);
        Assert.Equal("Bearer new-token", handler.Requests[4].Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task ExportAsync_WhenAFreshTokenIsRefused_Throws()
    {
        handler.RespondWith(HttpStatusCode.OK, Jwt).RespondWith(HttpStatusCode.Unauthorized);

        var error = await Assert.ThrowsAsync<LuisRequestException>(() => Client().ExportAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task ExportAsync_WhenThereIsNothingToExport_ReturnsAnEmptyPageWithNothingFurther()
    {
        // As the sandbox answers (external_systems/luis/export_20261222T125855Z.json).
        handler.RespondWith(HttpStatusCode.OK, Jwt).RespondWith(HttpStatusCode.OK, """{"Tags":[],"Records":0,"Further":false}""");

        var page = await Client().ExportAsync(TestContext.Current.CancellationToken);

        Assert.Empty(page.Tags!);
        Assert.Equal(0, page.Records);
        Assert.False(page.Further);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task ExportAsync_WhenLuisFails_Throws(HttpStatusCode status)
    {
        handler.RespondWith(HttpStatusCode.OK, Jwt).RespondWith(status);

        var error = await Assert.ThrowsAsync<LuisRequestException>(() => Client().ExportAsync(TestContext.Current.CancellationToken));

        Assert.Equal(status, error.StatusCode);
    }

    [Fact]
    public async Task ExportAsync_WhenTheTokenRequestFails_Throws()
    {
        handler.RespondWith(HttpStatusCode.Forbidden);

        var error = await Assert.ThrowsAsync<LuisRequestException>(() => Client().ExportAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ExportAsync_WhenTheCredentialsAreNotConfigured_ThrowsWithoutCallingLuis()
    {
        var client = Client(new LuisTokenRequestOptions { UserId = "lis-user", Password = " " });

        var error = await Assert.ThrowsAsync<LuisRequestException>(() => client.ExportAsync(TestContext.Current.CancellationToken));

        Assert.Contains("LuisApi:TokenRequest:Password", error.Message, StringComparison.Ordinal);
        Assert.Contains("LuisApi:TokenRequest:CallerId", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("LuisApi:TokenRequest:UserId", error.Message, StringComparison.Ordinal);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ExportAsync_WhenTheCredentialsAreRefused_Throws()
    {
        // As the sandbox answers wrong credentials.
        handler.RespondWith(HttpStatusCode.BadRequest, "Invalid Credentials");

        var error = await Assert.ThrowsAsync<LuisRequestException>(() => Client().ExportAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ExportAsync_WhenTheTokenResponseHasNoToken_Throws()
    {
        handler.RespondWith(HttpStatusCode.OK, """{"expires":3600}""");

        await Assert.ThrowsAsync<LuisRequestException>(() => Client().ExportAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("abc.def.ghi", "abc.def.ghi")]
    [InlineData("  abc.def.ghi \n", "abc.def.ghi")]
    [InlineData("\"abc.def.ghi\"", "abc.def.ghi")]
    [InlineData("Bearer abc.def.ghi", "abc.def.ghi")]
    [InlineData("{\"token\":\"abc.def.ghi\"}", "abc.def.ghi")]
    [InlineData("{\"access_token\":\"abc.def.ghi\",\"expires_in\":3600}", "abc.def.ghi")]
    [InlineData("{\"AccessToken\":\"Bearer abc.def.ghi\"}", "abc.def.ghi")]
    [InlineData("{\"jwt\":\"abc.def.ghi\"}", "abc.def.ghi")]
    [InlineData("{\"expires\":3600}", null)]
    [InlineData("{not json", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParseToken_ReadsTheTokenFromEachShapeOfResponse(string? body, string? expected)
    {
        Assert.Equal(expected, LuisClient.ParseToken(body));
    }

    private LuisClient Client(LuisTokenRequestOptions? credentials = null) => new(
        new HttpClient(handler),
        Options.Create(new LuisApiOptions
        {
            BaseUrl = "https://luis.example",
            TokenRequest = credentials ?? new LuisTokenRequestOptions { UserId = "lis-user", Password = "secret", CallerId = "LIS" },
        }),
        NullLogger<LuisClient>.Instance);
}
