// <copyright file="KrdsServiceCollectionExtensionsTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Defra.Livestock.Integrations.Krds;
using Defra.Livestock.Sdk.Strategies;
using Defra.Livestock.Sdk.Strategies.Context;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

public class KrdsServiceCollectionExtensionsTests
{
    [Fact]
    public void AddKrdsIntegration_WhenTheStrategyFrameworkIsAlreadyAdded_DoesNotAddItAgain()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddStrategyFramework();

        // Act
        services.AddKrdsIntegration(new ConfigurationBuilder().Build());

        // Assert
        services.Where(d => d.ServiceType == typeof(IOperatorContext)).ShouldHaveSingleItem();
        services.Where(d => d.ServiceType == typeof(IKrdsClient)).ShouldHaveSingleItem();
    }

    [Fact]
    public void AddKrdsIntegration_OnItsOwn_AddsTheStrategyFrameworkAndBindsItsOptions()
    {
        // Arrange
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["KrdsApi:BaseUrl"] = "http://krds.test/",
                ["KrdsApi:ClientId"] = "krds-client",
                ["KrdsApi:ClientSecret"] = TestSecrets.Create(),
            })
            .Build();

        // Act
        services.AddKrdsIntegration(configuration);

        // Assert
        services.Where(d => d.ServiceType == typeof(IOperatorContext)).ShouldHaveSingleItem();
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IOptions<KrdsApiOptions>>().Value.BaseUrl.ShouldBe("http://krds.test/");
    }
}
