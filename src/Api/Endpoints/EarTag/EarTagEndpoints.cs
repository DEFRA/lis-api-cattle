// <copyright file="EarTagEndpoints.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Endpoints.EarTag;

using System.Text.Json.Nodes;
using Defra.Livestock.Api.Authentication;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Extensions;
using Defra.Livestock.Api.Interfaces;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Models.Responses;
using Defra.Livestock.Api.Validation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.OpenApi;

/// <summary>
/// Provides endpoint mappings for listing a holding's ear tags and changing an ear tag's status.
/// </summary>
public static class EarTagEndpoints
{
    private const string StatusParameter = "status";

    /// <summary>
    /// Maps the versioned ear tag endpoints onto the supplied route builder.
    /// </summary>
    /// <param name="app">The endpoint route builder to which the endpoints are added.</param>
    /// <returns>The supplied endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapEarTagEndpoints(this IEndpointRouteBuilder app)
    {
        var versionOne = app.NewVersionedApi(OpenApiMetadata.Tag)
            .MapGroup(RouteNames.ApiVersionRoot)
            .HasApiVersion(1.0)
            .RequireServiceToServiceAuthorization()
            .WithTags(OpenApiMetadata.Tag);

        versionOne.MapGet($"/{RouteNames.Holdings}/{{county}}/{{parish}}/{{holding}}/{RouteNames.EarTags}", GetEarTagsForHolding)
            .WithPublicApi()
            .WithName(OpenApiMetadata.GetEarTagsForHoldingRoute.Name)
            .WithSummary(OpenApiMetadata.GetEarTagsForHoldingRoute.Summary)
            .WithDescription(OpenApiMetadata.GetEarTagsForHoldingRoute.Description)
            .AddOpenApiOperationTransformer(ListAllowedStatusValues)
            .Produces<IReadOnlyList<EarTagSummaryResponse>>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        var group = versionOne.MapGroup(RouteNames.EarTags);

        group.MapGet("/{tag}", GetEarTag)
            .WithPublicApi()
            .WithName(OpenApiMetadata.GetEarTagRoute.Name)
            .WithSummary(OpenApiMetadata.GetEarTagRoute.Summary)
            .WithDescription(OpenApiMetadata.GetEarTagRoute.Description)
            .Produces<EarTagResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        MapStatusChange(group, true, "/{tag}/use", MarkEarTagUsed, OpenApiMetadata.MarkEarTagUsedRoute.Name, OpenApiMetadata.MarkEarTagUsedRoute.Summary, OpenApiMetadata.MarkEarTagUsedRoute.Description);
        MapStatusChange(group, false, "/{tag}/cancel", CancelEarTag, OpenApiMetadata.CancelEarTagRoute.Name, OpenApiMetadata.CancelEarTagRoute.Summary, OpenApiMetadata.CancelEarTagRoute.Description);
        MapStatusChange(group, false, "/{tag}/reinstate", ReinstateEarTag, OpenApiMetadata.ReinstateEarTagRoute.Name, OpenApiMetadata.ReinstateEarTagRoute.Summary, OpenApiMetadata.ReinstateEarTagRoute.Description);
        MapStatusChange(group, false, "/{tag}/death", RecordEarTagDeath, OpenApiMetadata.RecordEarTagDeathRoute.Name, OpenApiMetadata.RecordEarTagDeathRoute.Summary, OpenApiMetadata.RecordEarTagDeathRoute.Description);
        MapStatusChange(group, false, "/{tag}/resurrect", ResurrectEarTag, OpenApiMetadata.ResurrectEarTagRoute.Name, OpenApiMetadata.ResurrectEarTagRoute.Summary, OpenApiMetadata.ResurrectEarTagRoute.Description);

        return app;
    }

    private static void MapStatusChange(
        RouteGroupBuilder group,
        bool isPublic,
        string pattern,
        Delegate handler,
        string name,
        string summary,
        string description)
    {
       var action = group.MapPost(pattern, handler)
            .WithName(name)
            .WithSummary(summary)
            .WithDescription(description)
            .AddEndpointFilter<ValidationFilter<EarTagStatusChangeRequest>>()
            .Accepts<EarTagStatusChangeRequest>("application/json")
            .Produces<EarTagResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

       if (isPublic)
       {
           action.WithPublicApi();
       }
    }

    // The status filter is bound as a string so that an unknown value is a 400 problem from the service rather than a
    // binding failure, and so the codes match the response's status; this publishes the codes as its allowed values.
    private static Task ListAllowedStatusValues(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        var status = operation.Parameters?.FirstOrDefault(p => p.Name == StatusParameter && p.In == ParameterLocation.Query);
        if (status?.Schema is OpenApiSchema schema)
        {
            schema.Enum = [.. EarTagStatusCodes.All.Select(code => (JsonNode)JsonValue.Create(code))];
        }

        return Task.CompletedTask;
    }

    // Service exceptions (ArgumentException 400, NotFoundException 404, ConflictException 409) are turned into
    // problem details by ApiExceptionHandler.
    private static async Task<IResult> GetEarTagsForHolding(
        string county,
        string parish,
        string holding,
        [FromQuery(Name = StatusParameter)] string? status,
        [FromServices] IEarTagService earTagService,
        CancellationToken cancellationToken) =>
        Results.Ok(await earTagService.GetForHoldingAsync($"{county}/{parish}/{holding}", status, cancellationToken));

    private static async Task<IResult> GetEarTag(
        string tag,
        [FromServices] IEarTagService earTagService,
        CancellationToken cancellationToken) =>
        Results.Ok(await earTagService.GetAsync(tag, cancellationToken));

    private static async Task<IResult> MarkEarTagUsed(
        string tag,
        [FromBody] EarTagStatusChangeRequest request,
        [FromServices] IEarTagService earTagService,
        CancellationToken cancellationToken) =>
        Results.Ok(await earTagService.MarkUsedAsync(tag, request.ChangedBy, cancellationToken));

    private static async Task<IResult> CancelEarTag(
        string tag,
        [FromBody] EarTagStatusChangeRequest request,
        [FromServices] IEarTagService earTagService,
        CancellationToken cancellationToken) =>
        Results.Ok(await earTagService.CancelAsync(tag, request.Reason ?? string.Empty, request.ChangedBy, cancellationToken));

    private static async Task<IResult> ReinstateEarTag(
        string tag,
        [FromBody] EarTagStatusChangeRequest request,
        [FromServices] IEarTagService earTagService,
        CancellationToken cancellationToken) =>
        Results.Ok(await earTagService.ReinstateAsync(tag, request.Reason, request.ChangedBy, cancellationToken));

    private static async Task<IResult> RecordEarTagDeath(
        string tag,
        [FromBody] EarTagStatusChangeRequest request,
        [FromServices] IEarTagService earTagService,
        CancellationToken cancellationToken) =>
        Results.Ok(await earTagService.RecordDeathAsync(tag, request.Reason, request.ChangedBy, cancellationToken));

    private static async Task<IResult> ResurrectEarTag(
        string tag,
        [FromBody] EarTagStatusChangeRequest request,
        [FromServices] IEarTagService earTagService,
        CancellationToken cancellationToken) =>
        Results.Ok(await earTagService.ResurrectAsync(tag, request.Reason, request.ChangedBy, cancellationToken));
}
