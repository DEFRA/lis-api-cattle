// <copyright file="EndpointListing.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Logging;

using System.Globalization;
using Asp.Versioning;
using Defra.Livestock.Api.Configurations.Metadata;
using Microsoft.AspNetCore.Authorization;

/// <summary>
/// Lists every endpoint the service has mapped, and logs them once the service has started, so the routes a
/// deployed instance answers can be read from its start-up logs.
/// </summary>
public static partial class EndpointListing
{
    /// <summary>The value of <see cref="EndpointSummary.Access"/> for an endpoint that needs no authorization.</summary>
    public const string Anonymous = "anonymous";

    /// <summary>The endpoint is in the public OpenAPI document, and so in the internal one too.</summary>
    public const string PublicApi = "public";

    /// <summary>The endpoint is only in the internal OpenAPI document.</summary>
    public const string InternalApi = "internal";

    /// <summary>The endpoint is in no OpenAPI document, such as the OpenAPI documents and Scalar UI themselves.</summary>
    public const string NotInOpenApi = "none";

    private const string VersionParameter = "{version:apiVersion}";

    // Matches OpenApiConfiguration's group name format, which gives the URL segment: 1.0 becomes "1" in /v1/.
    private const string VersionFormat = "VVV";

    /// <summary>
    /// Logs every endpoint once the application has started, when all of them have been mapped.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <returns>The supplied application.</returns>
    public static WebApplication LogEndpointsOnStartup(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.Lifetime.ApplicationStarted.Register(() =>
        {
            var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(EndpointListing));
            Log(logger, Describe(((IEndpointRouteBuilder)app).DataSources));
        });

        return app;
    }

    /// <summary>
    /// Describes every routed endpoint in the data sources, ordered by route and then method. An endpoint mapped for
    /// several API versions is listed once per version.
    /// </summary>
    /// <param name="dataSources">The application's endpoint data sources.</param>
    /// <returns>The endpoints.</returns>
    public static IReadOnlyList<EndpointSummary> Describe(IEnumerable<EndpointDataSource> dataSources)
    {
        ArgumentNullException.ThrowIfNull(dataSources);

        return dataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(Summarise)
            .Distinct()
            .OrderBy(endpoint => endpoint.Route, StringComparer.Ordinal)
            .ThenBy(endpoint => endpoint.Methods, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Writes the number of endpoints, then one line per endpoint.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="endpoints">The endpoints, from <see cref="Describe"/>.</param>
    public static void Log(ILogger logger, IReadOnlyList<EndpointSummary> endpoints)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(endpoints);

        LogEndpointCount(logger, endpoints.Count);
        foreach (var endpoint in endpoints)
        {
            LogEndpoint(logger, endpoint.Methods, endpoint.Route, endpoint.Name ?? "-", endpoint.Access, endpoint.OpenApi);
        }
    }

    private static IEnumerable<EndpointSummary> Summarise(RouteEndpoint endpoint)
    {
        // Routing matches with or without a trailing slash, so "/v1/moves/" from a group is listed as "/v1/moves".
        var template = "/" + (endpoint.RoutePattern.RawText ?? string.Empty).Trim('/');
        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is { Count: > 0 } httpMethods
            ? string.Join(',', httpMethods)
            : "ANY";
        var name = endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName;
        var access = AccessOf(endpoint.Metadata);
        var openApi = OpenApiOf(endpoint.Metadata);

        foreach (var route in RoutesFor(template, endpoint.Metadata))
        {
            yield return new EndpointSummary(methods, route, name, access, openApi);
        }
    }

    private static string OpenApiOf(EndpointMetadataCollection metadata)
    {
        if (metadata.GetMetadata<IExcludeFromDescriptionMetadata>() is { ExcludeFromDescription: true })
        {
            return NotInOpenApi;
        }

        return metadata.GetMetadata<PublicApiMetadata>() is not null ? PublicApi : InternalApi;
    }

    private static IEnumerable<string> RoutesFor(string template, EndpointMetadataCollection metadata)
    {
        if (!template.Contains(VersionParameter, StringComparison.Ordinal))
        {
            return [template];
        }

        var versions = metadata.GetMetadata<ApiVersionMetadata>()?.Map(ApiVersionMapping.Explicit).DeclaredApiVersions;
        if (versions is not { Count: > 0 })
        {
            return [template];
        }

        return versions.Select(version =>
            template.Replace(VersionParameter, version.ToString(VersionFormat, CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }

    private static string AccessOf(EndpointMetadataCollection metadata)
    {
        if (metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return Anonymous;
        }

        var requirements = metadata.GetOrderedMetadata<IAuthorizeData>();
        if (requirements.Count == 0)
        {
            return Anonymous;
        }

        return string.Join(
            ',',
            requirements.Select(data => data.Policy ?? "authenticated").Distinct(StringComparer.Ordinal));
    }
}
