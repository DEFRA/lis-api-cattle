// <copyright file="ErrorSources.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// Where an error stored against an animal or a movement came from.
/// </summary>
public static class ErrorSources
{
    /// <summary>An error CTS reported.</summary>
    public const string Cts = "cts";

    /// <summary>An error LIS's own validation found when the bundle was processed.</summary>
    public const string Api = "api";
}
