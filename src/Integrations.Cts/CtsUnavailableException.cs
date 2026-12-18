// <copyright file="CtsUnavailableException.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

/// <summary>
/// CTS could not take a request for now (unavailable, timed out or a 5xx), so the message is tried again.
/// </summary>
public sealed class CtsUnavailableException : Exception
{
    public CtsUnavailableException()
    {
    }

    public CtsUnavailableException(string message)
        : base(message)
    {
    }

    public CtsUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
