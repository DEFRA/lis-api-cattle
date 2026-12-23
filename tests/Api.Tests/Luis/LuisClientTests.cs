// <copyright file="LuisClientTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Luis;

using System.Net;
using System.Text.Json;
using Defra.Livestock.Api.Tests.Upstream;
using Defra.Livestock.Integrations.Luis;
using Defra.Livestock.Messaging.Correlation;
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

    [Fact]
    public async Task ExportAsync_WithABaseUrlPath_KeepsItsLastSegment()
    {
        handler.RespondWith(HttpStatusCode.OK, Jwt).RespondWith(HttpStatusCode.OK, LuisSamples.PageJson);

        await Client(settings: new LuisApiOptions { BaseUrl = "https://luis.example/luis" }).ExportAsync(TestContext.Current.CancellationToken);

        handler.Requests[0].RequestUri!.ToString().ShouldBe("https://luis.example/luis/Api/1.0/RequestToken");
        handler.Requests[1].RequestUri!.ToString().ShouldBe("https://luis.example/luis/Hsa/1.0/Export");
    }

    [Fact]
    public async Task ExportAsync_SendsTheCorrelationIdOnEveryCall()
    {
        handler.RespondWith(HttpStatusCode.OK, Jwt).RespondWith(HttpStatusCode.OK, LuisSamples.PageJson);
        CorrelationIdContext.Value = "corr-luis";

        try
        {
            await Client().ExportAsync(TestContext.Current.CancellationToken);
        }
        finally
        {
            CorrelationIdContext.Value = null;
        }

        handler.Requests.ShouldAllBe(r => r.Headers.GetValues(CorrelationIdContext.HeaderName).Single() == "corr-luis");
    }

    [Fact]
    public async Task ExportAsync_WithoutACorrelationId_SendsNoCorrelationHeader()
    {
        handler.RespondWith(HttpStatusCode.OK, Jwt).RespondWith(HttpStatusCode.OK, LuisSamples.PageJson);

        await Client().ExportAsync(TestContext.Current.CancellationToken);

        handler.Requests.ShouldAllBe(r => !r.Headers.Contains(CorrelationIdContext.HeaderName));
    }

    [Theory]
    [InlineData("{not the export")]
    [InlineData("[1, 2]")]
    public async Task ExportAsync_WhenTheBodyIsNotTheExport_Throws(string body)
    {
        handler.RespondWith(HttpStatusCode.OK, Jwt).RespondWith(HttpStatusCode.OK, body);

        var error = await Should.ThrowAsync<LuisRequestException>(() => Client().ExportAsync(TestContext.Current.CancellationToken));

        error.InnerException.ShouldBeOfType<JsonException>();
    }

    [Fact]
    public async Task ExportAsync_WhenTheBodyIsNull_Throws()
    {
        handler.RespondWith(HttpStatusCode.OK, Jwt).RespondWith(HttpStatusCode.OK, "null");

        var error = await Should.ThrowAsync<LuisRequestException>(() => Client().ExportAsync(TestContext.Current.CancellationToken));

        error.Message.ShouldContain("empty body", Case.Sensitive);
    }

    [Fact]
    public async Task ExportAsync_WhenLuisDoesNotAnswerInTime_Throws()
    {
        var client = Client(settings: new LuisApiOptions { TimeoutMilliseconds = 50 }, handler: new FailingHandler(async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        var error = await Should.ThrowAsync<LuisRequestException>(() => client.ExportAsync(TestContext.Current.CancellationToken));

        error.Message.ShouldContain("did not answer within 50 ms", Case.Sensitive);
        error.InnerException.ShouldBeAssignableTo<OperationCanceledException>();
    }

    [Fact]
    public async Task ExportAsync_WhenLuisCannotBeReached_Throws()
    {
        var client = Client(handler: new FailingHandler(_ => throw new HttpRequestException("connection refused")));

        var error = await Should.ThrowAsync<LuisRequestException>(() => client.ExportAsync(TestContext.Current.CancellationToken));

        error.Message.ShouldContain("could not be reached", Case.Sensitive);
        error.InnerException.ShouldBeOfType<HttpRequestException>();
        error.StatusCode.ShouldBeNull();
    }

    [Fact]
    public async Task ExportAsync_WhenTheCallerCancels_DoesNotWrapTheCancellation()
    {
        using var stopping = new CancellationTokenSource();
        var client = Client(handler: new FailingHandler(async ct =>
        {
            await stopping.CancelAsync();
            ct.ThrowIfCancellationRequested();
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        await Should.ThrowAsync<OperationCanceledException>(() => client.ExportAsync(stopping.Token));
    }

    [Fact]
    public void TheClient_NeedsAnHttpClient()
    {
        Should.Throw<ArgumentNullException>(() => new LuisClient(
            null!,
            Options.Create(new LuisApiOptions()),
            NullLogger<LuisClient>.Instance));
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

    private LuisClient Client(
        LuisTokenRequestOptions? credentials = null,
        LuisApiOptions? settings = null,
        HttpMessageHandler? handler = null)
    {
        settings ??= new LuisApiOptions();
        if (string.IsNullOrEmpty(settings.BaseUrl))
        {
            settings.BaseUrl = "https://luis.example";
        }

        settings.TokenRequest = credentials ?? new LuisTokenRequestOptions { UserId = "lis-user", Password = "secret", CallerId = "LIS" };
        return new LuisClient(new HttpClient(handler ?? this.handler), Options.Create(settings), NullLogger<LuisClient>.Instance);
    }

    /// <summary>Answers every request with the given function, for failures the stub cannot queue.</summary>
    private sealed class FailingHandler(Func<CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri!.AbsolutePath.EndsWith("/RequestToken", StringComparison.Ordinal)
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Jwt) })
                : respond(cancellationToken);
    }
}
