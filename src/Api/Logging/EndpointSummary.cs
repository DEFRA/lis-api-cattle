// <copyright file="EndpointSummary.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Logging;

/// <summary>
/// One route the service answers, as listed by <see cref="EndpointListing"/>.
/// </summary>
/// <param name="Methods">The HTTP methods, comma-separated, or <c>ANY</c> when the endpoint takes every method.</param>
/// <param name="Route">The route, with the API version filled in and no trailing slash (for example <c>/v1/moves</c>).</param>
/// <param name="Name">The endpoint name, used as the OpenAPI operation ID, when it has one.</param>
/// <param name="Access">The authorization policy the endpoint requires, or <c>anonymous</c>.</param>
/// <param name="OpenApi">Which OpenAPI documents describe the endpoint: <see cref="EndpointListing.PublicApi"/> (public and
/// internal), <see cref="EndpointListing.InternalApi"/> (internal only) or <see cref="EndpointListing.NotInOpenApi"/>.</param>
public sealed record EndpointSummary(string Methods, string Route, string? Name, string Access, string OpenApi);
