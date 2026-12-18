// <copyright file="MoveEndpoints.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Endpoints.Move;

using Defra.Livestock.Api.Authentication;
using Defra.Livestock.Api.Correlation;
using Defra.Livestock.Api.Extensions;
using Defra.Livestock.Api.Messaging.Move;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Models.Responses;
using Defra.Livestock.Api.Validation;
using Defra.Livestock.Messaging.Correlation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

/// <summary>
/// Provides endpoint mappings for cattle move bundle operations submitted by the cattle-move BFF.
/// </summary>
public static class MoveEndpoints
{
    /// <summary>
    /// Maps the versioned cattle move bundle endpoints onto the supplied route builder.
    /// </summary>
    /// <param name="app">The endpoint route builder to which the endpoints are added.</param>
    /// <returns>The supplied endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapMoveEndpoints(this IEndpointRouteBuilder app)
    {
        var moveApi = app.NewVersionedApi(OpenApiMetadata.Tag);
        var versionOne = moveApi.MapGroup(RouteNames.ApiVersionRoot)
            .HasApiVersion(1.0)
            .RequireServiceToServiceAuthorization();
        var group = versionOne.MapGroup(RouteNames.Moves)
            .WithTags(OpenApiMetadata.Tag);

        group.MapPost("/", CreateMoveBundle)
            .WithPublicApi()
            .WithName(OpenApiMetadata.CreateMoveBundleRoute.Name)
            .WithSummary(OpenApiMetadata.CreateMoveBundleRoute.Summary)
            .WithDescription(OpenApiMetadata.CreateMoveBundleRoute.Description)
            .AddEndpointFilter<ValidationFilter<MoveBundleRequest>>()
            .Produces<MoveAcceptedResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return app;
    }

    private static async Task<IResult> CreateMoveBundle(
        [FromBody] MoveBundleRequest request,
        [FromServices] IMoveBundlePublisher publisher,
        CancellationToken cancellationToken)
    {
        // The shape was checked by the validation filter. The bundle is only queued here, so the caller is not kept
        // waiting for downstream systems. A queue failure surfaces as a ServiceUnavailableException, which the
        // exception handler turns into 503 so the BFF keeps the submission as a draft and retries.
        var message = new MoveBundleMessage
        {
            SubmissionId = Guid.NewGuid(),
            CorrelationId = CorrelationIdContext.Value,
            AcceptedAt = DateTimeOffset.UtcNow,
            Bundle = request,
        };

        await publisher.PublishAsync(message, cancellationToken);

        return Results.Ok(new MoveAcceptedResponse
        {
            Id = message.SubmissionId,
            ClientReference = request.ClientReference,
        });
    }
}
