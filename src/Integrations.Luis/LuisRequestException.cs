// <copyright file="LuisRequestException.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

using System.Net;

/// <summary>
/// A call to LUIS failed: it answered with an error, timed out, or could not be reached.
/// </summary>
public sealed class LuisRequestException : Exception
{
    public LuisRequestException()
    {
    }

    public LuisRequestException(string message)
        : base(message)
    {
    }

    public LuisRequestException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public LuisRequestException(string message, HttpStatusCode statusCode)
        : base(message)
    {
        StatusCode = statusCode;
    }

    /// <summary>Gets the status LUIS answered with, when it answered.</summary>
    public HttpStatusCode? StatusCode { get; }
}
