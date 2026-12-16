// <copyright file="EndpointListing.logger.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Logging;

public static partial class EndpointListing
{
    [LoggerMessage(LogLevel.Information, "The service has started with {EndpointCount} endpoints")]
    private static partial void LogEndpointCount(ILogger logger, int endpointCount);

    [LoggerMessage(LogLevel.Information, "Endpoint {Methods} {Route} (name: {EndpointName}, access: {Access}, OpenAPI: {Visibility})")]
    private static partial void LogEndpoint(ILogger logger, string methods, string route, string endpointName, string access, string visibility);
}
