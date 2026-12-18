// <copyright file="EarTagTransitionException.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// Thrown when an ear tag is asked to make a status change its current status does not allow.
/// </summary>
public sealed class EarTagTransitionException : InvalidOperationException
{
    public EarTagTransitionException(string tag, EarTagStatus status, string action)
        : base($"Ear tag '{tag}' cannot be {action} because its status is {status.ToCode()}.")
    {
        Tag = tag;
        Status = status;
    }

    public string Tag { get; }

    public EarTagStatus Status { get; }
}
