// <copyright file="RegistrationEndpoints.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Endpoints.Registration;

using Defra.Livestock.Api.Authentication;
using Defra.Livestock.Api.Correlation;
using Defra.Livestock.Api.Extensions;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Models.Responses;
using Defra.Livestock.Api.Validation;
using Defra.Livestock.Messaging.Correlation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

/// <summary>
/// Provides endpoint mappings for cattle registration bundle operations.
/// </summary>
public static class RegistrationEndpoints
{
    /// <summary>
    /// Maps the versioned cattle registration bundle endpoints onto the supplied route builder.
    /// </summary>
    /// <param name="app">The endpoint route builder to which the endpoints are added.</param>
    /// <returns>The supplied endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapRegistrationEndpoints(this IEndpointRouteBuilder app)
    {
        var registrationApi = app.NewVersionedApi(OpenApiMetadata.Tag);
        var versionOne = registrationApi.MapGroup(RouteNames.ApiVersionRoot)
            .HasApiVersion(1.0)
            .RequireServiceToServiceAuthorization();
        var group = versionOne.MapGroup(RouteNames.Registrations)
            .WithTags(OpenApiMetadata.Tag);

        group.MapPost("/", CreateRegistrationBundle)
            .WithPublicApi()
            .WithName(OpenApiMetadata.CreateRegistrationBundleRoute.Name)
            .WithSummary(OpenApiMetadata.CreateRegistrationBundleRoute.Summary)
            .WithDescription(OpenApiMetadata.CreateRegistrationBundleRoute.Description)
            .AddEndpointFilter<ValidationFilter<RegistrationBundleRequest>>()
            .Produces<RegistrationAcceptedResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return app;
    }

    private static async Task<IResult> CreateRegistrationBundle(
        [FromBody] RegistrationBundleRequest request,
        [FromServices] IRegistrationBundlePublisher publisher,
        CancellationToken cancellationToken)
    {
        // The shape was checked by the validation filter. The bundle is only queued here; the worker stores it
        // and sends it to CTS, so the caller is not kept waiting for Postgres or CTS. A queue failure surfaces as
        // a ServiceUnavailableException, which the exception handler turns into 503.
        var message = new RegistrationBundleMessage
        {
            SubmissionId = Guid.NewGuid(),
            CorrelationId = CorrelationIdContext.Value,
            AcceptedAt = DateTimeOffset.UtcNow,
            Bundle = request,
        };

        await publisher.PublishAsync(message, cancellationToken);

        return Results.Ok(new RegistrationAcceptedResponse
        {
            Id = message.SubmissionId,
            ClientReference = request.ClientReference,
        });
    }
}
