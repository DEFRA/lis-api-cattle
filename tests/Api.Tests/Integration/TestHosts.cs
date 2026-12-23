// <copyright file="TestHosts.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using Microsoft.Extensions.Hosting;

/// <summary>
/// Builds the hosts the message bus tests start. Each wires only the part of the API under test, so it must not take
/// its environment from the machine: in Development, a host checks at build that every registered service can be made
/// (which a partial host cannot pass) and loads appsettings.Development.json.
/// </summary>
internal static class TestHosts
{
    /// <summary>The environment the test hosts run in; no settings file is named after it.</summary>
    public const string EnvironmentName = "IntegrationTest";

    /// <summary>Creates a host builder that behaves the same whatever DOTNET_ENVIRONMENT or ASPNETCORE_ENVIRONMENT says.</summary>
    /// <returns>The builder.</returns>
    public static HostApplicationBuilder CreateBuilder() =>
        Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = EnvironmentName });
}
