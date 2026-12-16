// <copyright file="RouteNames.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api;

/// <summary>
/// Provides route segment and path constants for API endpoints.
/// </summary>
public static class RouteNames
{
    /// <summary>
    /// The route template prefix for API versioning.
    /// </summary>
    public const string ApiVersionRoot = "/v{version:apiVersion}";

    /// <summary>
    /// The route segment for cattle endpoint.
    /// </summary>
    public const string Cattle = "cattle";

    /// <summary>
    /// The route segment for health check endpoint.
    /// </summary>
    public const string Health = "health";

    /// <summary>
    /// The route segment for holdings endpoint.
    /// </summary>
    public const string Holdings = "holdings";

    /// <summary>
    /// The route segment for registrations endpoint.
    /// </summary>
    public const string Registrations = "registrations";

    /// <summary>
    /// The route segment for users endpoint.
    /// </summary>
    public const string Users = "users";

    /// <summary>
    /// The route segment for animal-enrichment endpoint.
    /// </summary>
    public const string AnimalEnrichment = "animal-enrichment";

    /// <summary>
    /// The route segment for ear tag endpoints.
    /// </summary>
    public const string EarTags = "ear-tags";

    /// <summary>
    /// The route segment for move endpoints.
    /// </summary>
    public const string Moves = "moves";
}
