// <copyright file="ApiExceptionHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Exceptions;

using System.Diagnostics.CodeAnalysis;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Logging;
using Defra.Livestock.Sdk.Core.Exceptions;
using Defra.Livestock.Sdk.Strategies.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Serilog.Context;

[SuppressMessage(
    "Minor Code Smell",
    "S1075:URIs should not be hardcoded",
    Justification = "Necessary to reference httpstatuses.com")]
public sealed partial class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    private const string Http400BadRequestUrl = "https://httpstatuses.com/400";
    private const string Http400BadRequestDescription = "Bad Request";
    private const string Http403UnauthorizedAccessUrl = "https://httpstatuses.com/403";
    private const string Http403UnauthorizedAccessDescription = "Forbidden";
    private const string Http404NotFoundUrl = "https://httpstatuses.com/404";
    private const string Http404NotFoundDescription = "Not Found";
    private const string Http409ConflictUrl = "https://httpstatuses.com/409";
    private const string Http409ConflictDescription = "Conflict";
    private const string Http500InternalServerErrorUrl = "https://httpstatuses.com/500";
    private const string Http500InternalServerErrorDescription = "Internal Server Error";
    private const string Http503ServiceUnavailableUrl = "https://httpstatuses.com/503";
    private const string Http503ServiceUnavailableDescription = "Service Unavailable";

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (statusCode, title, type) = exception switch
        {
            BusinessRuleException => (StatusCodes.Status400BadRequest, Http400BadRequestDescription,
                Http400BadRequestUrl),
            ReferenceRuleException => (StatusCodes.Status400BadRequest, Http400BadRequestDescription,
                Http400BadRequestUrl),
            RequestValidationException => (StatusCodes.Status400BadRequest, Http400BadRequestDescription,
                Http400BadRequestUrl),
            ArgumentException => (StatusCodes.Status400BadRequest, Http400BadRequestDescription,
                Http400BadRequestUrl),
            UnauthorizedAccessException => (StatusCodes.Status403Forbidden, Http403UnauthorizedAccessDescription,
                Http403UnauthorizedAccessUrl),
            NotFoundException => (StatusCodes.Status404NotFound, Http404NotFoundDescription, Http404NotFoundUrl),
            EntityNotFoundException => (StatusCodes.Status404NotFound, Http404NotFoundDescription, Http404NotFoundUrl),
            ExistenceRuleException => (StatusCodes.Status404NotFound, Http404NotFoundDescription, Http404NotFoundUrl),
            ConflictException => (StatusCodes.Status409Conflict, Http409ConflictDescription, Http409ConflictUrl),
            ConflictRuleException => (StatusCodes.Status409Conflict, Http409ConflictDescription, Http409ConflictUrl),
            ServiceUnavailableException => (StatusCodes.Status503ServiceUnavailable,
                Http503ServiceUnavailableDescription, Http503ServiceUnavailableUrl),
            _ =>
                (StatusCodes.Status500InternalServerError, Http500InternalServerErrorDescription,
                    Http500InternalServerErrorUrl),
        };

        if (exception.IsCircuitBreakerOpen())
        {
            statusCode = StatusCodes.Status503ServiceUnavailable;
            title = Http503ServiceUnavailableDescription;
            type = Http503ServiceUnavailableUrl;
        }

        // Put useful values into the Serilog LogContext (works with Enrich.FromLogContext()). The correlation
        // middleware's scope has already unwound here, so the ID is read from the header it enforced.
        var correlationId = httpContext.Request.Headers[TraceHeaders.CdpRequestId].ToString();

        // Log the route template, not the raw path, which can carry personal data such as the Defra ID subject.
        var path = LoggableRequestPath.For(httpContext);

        using (LogContext.PushProperty("CorrelationId", correlationId))
        using (LogContext.PushProperty("TraceId", httpContext.TraceIdentifier))
        using (LogContext.PushProperty("Path", path))
        using (LogContext.PushProperty("StatusCode", statusCode))
        {
            if (statusCode >= 500)
            {
                LogUnhandledExceptionWhileProcessingRequestMethodPath(httpContext.Request.Method, path, exception);
            }
            else
            {
                LogRequestFailedWithStatusCodeTitleForMethodPath(
                    statusCode,
                    title,
                    httpContext.Request.Method,
                    path,
                    exception);
            }
        }

        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Type = type,
            Detail = exception.Message,
            Instance = httpContext.Request.Path,
            Extensions = { ["traceId"] = httpContext.TraceIdentifier, ["correlationId"] = correlationId, },
        };

        httpContext.Response.StatusCode = statusCode;

        // The exception handler clears response headers, so echo the correlation ID again.
        if (!string.IsNullOrEmpty(correlationId))
        {
            httpContext.Response.Headers[TraceHeaders.CdpRequestId] = correlationId;
        }

        await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);

        return true; // exception handled
    }
}
