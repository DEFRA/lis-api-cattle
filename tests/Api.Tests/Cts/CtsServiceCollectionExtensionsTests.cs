// <copyright file="CtsServiceCollectionExtensionsTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Integrations.Cts;
using Defra.Livestock.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

public class CtsServiceCollectionExtensionsTests
{
    [Fact]
    public void AddCtsIntegration_RegistersTheCtsWebClientAndAClock()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        services.AddCtsIntegration(new ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();
        Assert.IsType<CtsWebClient>(provider.GetRequiredService<ICtsWebClient>());
        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
    }

    [Fact]
    public void AddCtsIntegration_KeepsAClockThatIsAlreadyRegistered()
    {
        var services = new ServiceCollection();
        var clock = new FixedClock();
        services.AddSingleton<TimeProvider>(clock);

        services.AddCtsIntegration(new ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();
        Assert.Same(clock, provider.GetRequiredService<TimeProvider>());
    }

    [Fact]
    public void AddCtsIntegration_SubscribesToTheCattleEventsAndMonitorsTheCtsQueue()
    {
        var services = new ServiceCollection();

        services.AddCtsIntegration(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CtsQueue:QueueUrl"] = "http://localhost:4566/000000000000/lis_cattle_cts",
            ["CtsQueue:DeadLetterQueueUrl"] = "http://localhost:4566/000000000000/lis_cattle_cts_dlq",
        }).Build());

        Assert.Contains(services, d => d.ServiceType == typeof(ICattleEventSubscriber) && d.ImplementationType == typeof(CtsCattleEventSubscriber));
        var queue = Assert.Single(services, d => d.ServiceType == typeof(MonitoredQueue)).ImplementationInstance;
        Assert.Equal(
            new MonitoredQueue("cts", "http://localhost:4566/000000000000/lis_cattle_cts", "http://localhost:4566/000000000000/lis_cattle_cts_dlq"),
            queue);
    }

    [Fact]
    public void AddCtsIntegration_WithoutAQueue_MonitorsNothing()
    {
        var services = new ServiceCollection();

        services.AddCtsIntegration(new ConfigurationBuilder().Build());

        Assert.DoesNotContain(services, d => d.ServiceType == typeof(MonitoredQueue));
    }

    private sealed class FixedClock : TimeProvider;
}
