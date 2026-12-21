// <copyright file="CorrelationIdExtensions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Correlation;

/// <summary>
/// Registers correlation ID enforcement and propagation (Correlation ID standard).
/// </summary>
public static class CorrelationIdExtensions
{
    /// <summary>
    /// Adds the correlation middleware, and the handler that puts <c>x-cdp-request-id</c> on outbound HTTP calls from
    /// clients that opt in with <see cref="AddCorrelationIdHeader"/>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The supplied service collection.</returns>
    public static IServiceCollection AddCorrelationId(this IServiceCollection services)
    {
        services.AddProblemDetails();
        services.AddTransient<CorrelationIdMiddleware>();
        services.AddTransient<CorrelationIdHeaderHandler>();
        return services;
    }

    /// <summary>
    /// Puts <c>x-cdp-request-id</c> on the client's outbound calls, from an HTTP request or a queue message alike (see
    /// <see cref="CorrelationIdHeaderHandler"/>).
    /// </summary>
    /// <param name="builder">The HTTP client builder.</param>
    /// <returns>The supplied HTTP client builder.</returns>
    public static IHttpClientBuilder AddCorrelationIdHeader(this IHttpClientBuilder builder) =>
        builder.AddHttpMessageHandler<CorrelationIdHeaderHandler>();

    /// <summary>
    /// Enforces the correlation header and captures it for outbound calls. Must run after routing (implicit in a
    /// minimal API host) so endpoint metadata is available, and before authentication so its logs carry the ID.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <returns>The supplied application builder.</returns>
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();
        return app;
    }

    /// <summary>
    /// Exempts the endpoints from requiring the correlation header (health checks, OpenAPI documents).
    /// </summary>
    /// <typeparam name="TBuilder">The endpoint convention builder type.</typeparam>
    /// <param name="builder">The endpoint or group builder.</param>
    /// <returns>The supplied builder.</returns>
    public static TBuilder WithoutCorrelationIdCheck<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.Add(endpoint => endpoint.Metadata.Add(new IgnoreCorrelationIdCheck()));
        return builder;
    }
}
