// <copyright file="OpenApiMetadata.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Endpoints.Move;

/// <summary>
/// Contains OpenAPI metadata for cattle move endpoints.
/// </summary>
public static class OpenApiMetadata
{
    /// <summary>Gets the OpenAPI tag applied to move endpoints.</summary>
    public const string Tag = nameof(RouteNames.Moves);

    /// <summary>Contains metadata for the create-move-bundle endpoint.</summary>
    public static class CreateMoveBundleRoute
    {
        /// <summary>Gets the endpoint route name.</summary>
        public const string Name = "CreateMoveBundle";

        /// <summary>Gets the endpoint summary.</summary>
        public const string Summary = "Submit a cattle move bundle.";

        /// <summary>Gets the endpoint description.</summary>
        public const string Description =
            "Checks the shape of a bundle of cattle moves on to or off a holding and queues it, returning the bundle ID at once. " +
            "The bundle is then sent to CTS as one Movement request in the background.";
    }
}
