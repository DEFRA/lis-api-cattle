// <copyright file="MoveEndpointsTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using System.Net;
using System.Net.Http.Json;
using Asp.Versioning;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Correlation;
using Defra.Livestock.Api.Endpoints.Move;
using Defra.Livestock.Api.Exceptions;
using Defra.Livestock.Api.Messaging.Move;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Models.Responses;
using Defra.Livestock.Api.Tests.Authentication;
using Defra.Livestock.Api.Validation;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;

public class MoveEndpointsTests
{
    [Fact]
    public void MapMoveEndpoints_MapsGroupAndRouteSuccessfully()
    {
        // Arrange
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        var app = builder.Build();
        app.UseTestServiceToServiceAuthentication();

        // Act
        var returned = app.MapMoveEndpoints();

        // Assert
        Assert.NotNull(returned);
    }

    [Fact]
    public async Task CreateMoveBundle_QueuesTheBundleAndReturnsItsId()
    {
        // Arrange
        var publisher = new Mock<IMoveBundlePublisher>();
        MoveBundleMessage? published = null;
        publisher
            .Setup(p => p.PublishAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MoveBundleMessage, CancellationToken>((message, _) => published = message)
            .Returns(Task.CompletedTask);
        await using var app = await StartAppAsync(publisher.Object);

        // Act
        var response = await PostWithCorrelationIdAsync(app, ValidRequest(), "corr-1061");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<MoveAcceptedResponse>(TestContext.Current.CancellationToken);
        Assert.NotNull(result);
        Assert.NotEqual(Guid.Empty, result.Id);
        Assert.Equal("MOV-1061", result.ClientReference);
        Assert.Equal(MoveAcceptedResponse.AcceptedStatus, result.Status);

        Assert.NotNull(published);
        Assert.Equal(result.Id, published.SubmissionId);
        Assert.Equal("corr-1061", published.CorrelationId);
        Assert.Equal("MOV-1061", published.Bundle.ClientReference);
        Assert.Equal("off", published.Bundle.Direction);
        Assert.Single(published.Bundle.Animals);
    }

    [Fact]
    public async Task CreateMoveBundle_GivesEveryBundleItsOwnId()
    {
        // Arrange
        var publisher = new Mock<IMoveBundlePublisher>();
        await using var app = await StartAppAsync(publisher.Object);

        // Act
        var first = await (await PostWithCorrelationIdAsync(app, ValidRequest(), "corr-1")).Content
            .ReadFromJsonAsync<MoveAcceptedResponse>(TestContext.Current.CancellationToken);
        var second = await (await PostWithCorrelationIdAsync(app, ValidRequest(), "corr-2")).Content
            .ReadFromJsonAsync<MoveAcceptedResponse>(TestContext.Current.CancellationToken);

        // Assert
        Assert.NotEqual(first!.Id, second!.Id);
    }

    [Fact]
    public async Task CreateMoveBundle_WhenSqsIsUnavailable_Returns503NotA500()
    {
        // Arrange
        var publisher = new Mock<IMoveBundlePublisher>();
        publisher
            .Setup(p => p.PublishAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ServiceUnavailableException("The move bundle could not be queued.", new HttpRequestException("connection refused")));
        await using var app = await StartAppAsync(publisher.Object);

        // Act
        var response = await PostWithCorrelationIdAsync(app, ValidRequest(), "corr-503");

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>(TestContext.Current.CancellationToken);
        Assert.NotNull(problem);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, problem.Status);
    }

    [Theory]
    [InlineData("on")]
    [InlineData("off")]
    [InlineData("ON")]
    public async Task CreateMoveBundle_AcceptsBothDirections(string direction)
    {
        // Arrange
        var request = ValidRequest();
        request.Direction = direction;
        var publisher = new Mock<IMoveBundlePublisher>();
        await using var app = await StartAppAsync(publisher.Object);

        // Act
        var response = await PostWithCorrelationIdAsync(app, request, "corr-direction");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(null, "on")]
    [InlineData("move", "on")]
    [InlineData("move", "off")]
    [InlineData("Death", "off")]
    public async Task CreateMoveBundle_AcceptsAMoveOrADeathOff(string? reason, string direction)
    {
        // Arrange
        var request = ValidRequest();
        request.Reason = reason;
        request.Direction = direction;
        if (MoveBundleRequestValidator.IsDeath(reason))
        {
            request.Animals[0].Death = ValidDeath();
        }

        var publisher = new Mock<IMoveBundlePublisher>();
        await using var app = await StartAppAsync(publisher.Object);

        // Act
        var response = await PostWithCorrelationIdAsync(app, request, "corr-reason");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("clientReference", "")]
    [InlineData("submittedBy", "")]
    [InlineData("cph", "101081234")]
    [InlineData("direction", "")]
    [InlineData("direction", "sideways")]
    [InlineData("reason", "sold")]
    [InlineData("reason", "death on")]
    [InlineData("earTag", "")]
    [InlineData("earTag", "UK 12 3456 1000034")]
    [InlineData("dateOfMove", "")]
    [InlineData("death", "missing")]
    [InlineData("death", "not a death bundle")]
    [InlineData("deathCph", "101081234")]
    [InlineData("deathDate", "")]
    [InlineData("deathReason", "")]
    public async Task CreateMoveBundle_WhenShapeIsInvalid_Returns400ProblemDetailsAndQueuesNothing(string field, string value)
    {
        // Arrange
        var request = ValidRequest();
        var animal = request.Animals[0];
        switch (field)
        {
            case "clientReference": request.ClientReference = value; break;
            case "submittedBy": request.SubmittedBy = value; break;
            case "cph": request.Holding.Cph = value; break;
            case "direction": request.Direction = value; break;
            case "reason" when value == "death on": request.Reason = "death"; request.Direction = "on"; break;
            case "reason": request.Reason = value; break;
            case "earTag": animal.EarTag = value; break;
            case "dateOfMove": animal.DateOfMove = default; break;
            case "death" when value == "missing": request.Reason = "death"; break;
            case "death": animal.Death = ValidDeath(); break;
            case "deathCph": request.Reason = "death"; animal.Death = ValidDeath(); animal.Death.Cph = value; break;
            case "deathDate": request.Reason = "death"; animal.Death = ValidDeath(); animal.Death.DateOfDeath = default; break;
            case "deathReason": request.Reason = "death"; animal.Death = ValidDeath(); animal.Death.Reason = value; break;
        }

        var publisher = new Mock<IMoveBundlePublisher>();
        await using var app = await StartAppAsync(publisher.Object);

        // Act
        var response = await PostWithCorrelationIdAsync(app, request, "corr-400");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(TestContext.Current.CancellationToken);
        Assert.NotNull(problem);
        Assert.NotEmpty(problem.Errors);
        publisher.Verify(p => p.PublishAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateMoveBundle_WhenThereAreNoAnimals_Returns400AndQueuesNothing()
    {
        // Arrange
        var request = ValidRequest();
        request.Animals.Clear();
        var publisher = new Mock<IMoveBundlePublisher>();
        await using var app = await StartAppAsync(publisher.Object);

        // Act
        var response = await PostWithCorrelationIdAsync(app, request, "corr-400");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        publisher.Verify(p => p.PublishAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("", "clientReference")]
    [InlineData("", "holding")]
    [InlineData("", "submittedBy")]
    [InlineData("", "direction")]
    [InlineData("holding", "cph")]
    [InlineData("animal", "earTag")]
    [InlineData("animal", "dateOfMove")]
    public async Task CreateMoveBundle_WhenRequiredPropertyIsMissing_ReturnsBadRequest(
        string section,
        string property)
    {
        // Arrange
        var payload = System.Text.Json.Nodes.JsonNode.Parse(
            """
            {
              "clientReference": "MOV-1061",
              "holding": { "cph": "10/081/1234" },
              "submittedBy": "system",
              "direction": "off",
              "animals": [{
                "earTag": "UK 12 3456 100003",
                "dateOfMove": "2026-11-01"
              }]
            }
            """);
        Assert.NotNull(payload);
        var target = section switch
        {
            "holding" => payload["holding"],
            "animal" => payload["animals"]?[0],
            _ => payload,
        };
        Assert.NotNull(target);
        Assert.True(target.AsObject().Remove(property));

        var publisher = new Mock<IMoveBundlePublisher>();
        await using var app = await StartAppAsync(publisher.Object);

        // Act
        var response = await app.GetAuthenticatedTestClient().PostAsJsonAsync(
            "/v1/moves/",
            payload,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        publisher.Verify(
            p => p.PublishAsync(It.IsAny<MoveBundleMessage>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private static MoveBundleRequest ValidRequest() => new()
    {
        ClientReference = "MOV-1061",
        Holding = new HoldingRequest { Cph = "10/081/1234" },
        SubmittedBy = "system",
        Direction = "off",
        Animals =
        [
            new AnimalMoveRequest
            {
                EarTag = "UK 12 3456 100003",
                DateOfMove = new DateOnly(2026, 11, 1),
            },
        ],
    };

    private static DeathRequest ValidDeath() => new()
    {
        Cph = "20/123/4567",
        DateOfDeath = new DateOnly(2026, 10, 31),
        Reason = "slaughtered",
    };

    private static async Task<WebApplication> StartAppAsync(IMoveBundlePublisher publisher)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddTestServiceToServiceAuthentication();
        builder.Services.AddApiVersioning(options => options.ApiVersionReader = new UrlSegmentApiVersionReader());
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.Services.AddCorrelationId();
        builder.Services.AddScoped<FluentValidation.IValidator<MoveBundleRequest>, MoveBundleRequestValidator>();
        builder.Services.AddSingleton(publisher);
        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseCorrelationId();
        app.UseTestServiceToServiceAuthentication();
        app.MapMoveEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static async Task<HttpResponseMessage> PostWithCorrelationIdAsync(WebApplication app, MoveBundleRequest request, string correlationId)
    {
        var client = app.GetAuthenticatedTestClient();
        client.DefaultRequestHeaders.Add(TraceHeaders.CdpRequestId, correlationId);
        return await client.PostAsJsonAsync("/v1/moves/", request, TestContext.Current.CancellationToken);
    }
}
