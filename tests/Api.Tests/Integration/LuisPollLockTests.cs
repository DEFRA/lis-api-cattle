// <copyright file="LuisPollLockTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using Defra.Livestock.Integrations.Luis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Npgsql;

/// <summary>
/// The LUIS download lock on a real Postgres: only one holder at a time, and the worker skips a download while
/// another instance holds it.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LuisPollLockTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task TheLock_HasOneHolderAtATime_AndIsFreeAgainOnceReleased()
    {
        await using var dataSource = NpgsqlDataSource.Create(postgres.ConnectionString);
        var first = new PostgresLuisPollLock(dataSource);
        var second = new PostgresLuisPollLock(dataSource);

        var held = await first.TryAcquireAsync(TestContext.Current.CancellationToken);
        held.ShouldNotBeNull();
        (await second.TryAcquireAsync(TestContext.Current.CancellationToken)).ShouldBeNull();

        await held.DisposeAsync();
        var again = await second.TryAcquireAsync(TestContext.Current.CancellationToken);
        again.ShouldNotBeNull();
        await again.DisposeAsync();
    }

    [Fact]
    public async Task TheWorker_WhileAnotherInstanceHoldsTheLock_DoesNotDownload()
    {
        await using var dataSource = NpgsqlDataSource.Create(postgres.ConnectionString);
        var client = new Mock<ILuisClient>();
        var services = new ServiceCollection();
        services.AddScoped<ILuisPollLock>(_ => new PostgresLuisPollLock(dataSource));
        services.AddScoped(_ => new LuisExportPoller(
            client.Object,
            Mock.Of<ILuisImportQueue>(),
            Options.Create(new LuisApiOptions()),
            Options.Create(new LuisQueueOptions()),
            NullLogger<LuisExportPoller>.Instance));
        await using var provider = services.BuildServiceProvider();
        var worker = new LuisExportWorker(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new LuisApiOptions { BaseUrl = "https://luis.example" }),
            Options.Create(new LuisQueueOptions { QueueUrl = "q.fifo" }),
            TimeProvider.System,
            NullLogger<LuisExportWorker>.Instance);

        await using (await new PostgresLuisPollLock(dataSource).TryAcquireAsync(TestContext.Current.CancellationToken))
        {
            (await worker.RunOnceAsync(TestContext.Current.CancellationToken)).ShouldBeNull();
            client.Verify(c => c.ExportAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        client.Setup(c => c.ExportAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Integrations.Luis.Export.LuisExportResponse { Tags = [], Further = false });
        (await worker.RunOnceAsync(TestContext.Current.CancellationToken)).ShouldBe(new LuisExportRun(1, 0, false));
    }

    [Fact]
    public async Task TheWorker_WhenTheDownloadFails_LogsAndCarriesOn()
    {
        await using var dataSource = NpgsqlDataSource.Create(postgres.ConnectionString);
        var client = new Mock<ILuisClient>();
        client.Setup(c => c.ExportAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new LuisRequestException("down"));
        var services = new ServiceCollection();
        services.AddScoped<ILuisPollLock>(_ => new PostgresLuisPollLock(dataSource));
        services.AddScoped(_ => new LuisExportPoller(
            client.Object,
            Mock.Of<ILuisImportQueue>(),
            Options.Create(new LuisApiOptions()),
            Options.Create(new LuisQueueOptions()),
            NullLogger<LuisExportPoller>.Instance));
        await using var provider = services.BuildServiceProvider();
        var worker = new LuisExportWorker(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new LuisApiOptions { BaseUrl = "https://luis.example" }),
            Options.Create(new LuisQueueOptions { QueueUrl = "q.fifo" }),
            TimeProvider.System,
            NullLogger<LuisExportWorker>.Instance);

        (await worker.RunOnceAsync(TestContext.Current.CancellationToken)).ShouldBeNull();

        // The failed download released the lock.
        await using var held = await new PostgresLuisPollLock(dataSource).TryAcquireAsync(TestContext.Current.CancellationToken);
        held.ShouldNotBeNull();
    }
}
