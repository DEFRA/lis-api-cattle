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
        Assert.Single(services, d => d.ServiceType == typeof(IOperatorContext));
        Assert.Single(services, d => d.ServiceType == typeof(IKrdsClient));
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
        Assert.Single(services, d => d.ServiceType == typeof(IOperatorContext));
        using var provider = services.BuildServiceProvider();
        Assert.Equal("http://krds.test/", provider.GetRequiredService<IOptions<KrdsApiOptions>>().Value.BaseUrl);
    }
}
