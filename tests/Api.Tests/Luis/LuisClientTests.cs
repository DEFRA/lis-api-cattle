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

        handler.Requests[0].Method.ShouldBe(HttpMethod.Post);
        handler.Requests[0].RequestUri!.ToString().ShouldBe("https://luis.example/Api/1.0/RequestToken");
        handler.RequestBodies[0].ShouldBe("""{"UserId":"lis-user","Password":"secret","CallerId":"LIS"}""");
        handler.Requests[1].Method.ShouldBe(HttpMethod.Get);
        handler.Requests[1].RequestUri!.ToString().ShouldBe("https://luis.example/Hsa/1.0/Export");
        handler.Requests[1].Headers.Authorization!.ToString().ShouldBe($"Bearer {Jwt}");
        page.Tags!.Count.ShouldBe(2);
        page.Records.ShouldBe(2);
        page.Further.ShouldBeFalse();
        page.Tags[0].Tag!.PrintedTag.ShouldBe("UK240001304599");
        page.Tags[0].ApprovedTag!.TagClassName.ShouldBe("Flag");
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

        handler.Requests.Count(r => r.RequestUri!.AbsolutePath.EndsWith("/RequestToken", StringComparison.Ordinal)).ShouldBe(1);
        handler.Requests.Count.ShouldBe(3);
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

        page.Tags!.Count.ShouldBe(2);
        handler.Requests[4].Headers.Authorization!.ToString().ShouldBe("Bearer new-token");
    }

    [Fact]
    public async Task ExportAsync_WhenAFreshTokenIsRefused_Throws()
    {
        handler.RespondWith(HttpStatusCode.OK, Jwt).RespondWith(HttpStatusCode.Unauthorized);

        var error = await Should.ThrowAsync<LuisRequestException>(() => Client().ExportAsync(TestContext.Current.CancellationToken));

        error.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task ExportAsync_WhenThereIsNothingToExport_ReturnsAnEmptyPageWithNothingFurther()
    {
        // As the sandbox answers (external_systems/luis/export_20261222T125855Z.json).
        handler.RespondWith(HttpStatusCode.OK, Jwt).RespondWith(HttpStatusCode.OK, """{"Tags":[],"Records":0,"Further":false}""");

        var page = await Client().ExportAsync(TestContext.Current.CancellationToken);

        page.Tags!.ShouldBeEmpty();
        page.Records.ShouldBe(0);
        page.Further.ShouldBeFalse();
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task ExportAsync_WhenLuisFails_Throws(HttpStatusCode status)
    {
        handler.RespondWith(HttpStatusCode.OK, Jwt).RespondWith(status);

        var error = await Should.ThrowAsync<LuisRequestException>(() => Client().ExportAsync(TestContext.Current.CancellationToken));

        error.StatusCode.ShouldBe(status);
    }

    [Fact]
    public async Task ExportAsync_WhenTheTokenRequestFails_Throws()
    {
        handler.RespondWith(HttpStatusCode.Forbidden);

        var error = await Should.ThrowAsync<LuisRequestException>(() => Client().ExportAsync(TestContext.Current.CancellationToken));

        error.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        handler.Requests.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ExportAsync_WhenTheCredentialsAreNotConfigured_ThrowsWithoutCallingLuis()
    {
        var client = Client(new LuisTokenRequestOptions { UserId = "lis-user", Password = " " });

        var error = await Should.ThrowAsync<LuisRequestException>(() => client.ExportAsync(TestContext.Current.CancellationToken));

        error.Message.ShouldContain("LuisApi:TokenRequest:Password", Case.Sensitive);
        error.Message.ShouldContain("LuisApi:TokenRequest:CallerId", Case.Sensitive);
        error.Message.ShouldNotContain("LuisApi:TokenRequest:UserId", Case.Sensitive);
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task ExportAsync_WhenTheCredentialsAreRefused_Throws()
    {
        // As the sandbox answers wrong credentials.
        handler.RespondWith(HttpStatusCode.BadRequest, "Invalid Credentials");

        var error = await Should.ThrowAsync<LuisRequestException>(() => Client().ExportAsync(TestContext.Current.CancellationToken));

        error.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        handler.Requests.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ExportAsync_WhenTheTokenResponseHasNoToken_Throws()
    {
        handler.RespondWith(HttpStatusCode.OK, """{"expires":3600}""");

        await Should.ThrowAsync<LuisRequestException>(() => Client().ExportAsync(TestContext.Current.CancellationToken));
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
        LuisClient.ParseToken(body).ShouldBe(expected);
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
