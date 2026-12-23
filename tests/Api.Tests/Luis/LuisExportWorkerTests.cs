// <copyright file="LuisExportWorkerTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Luis;

using Defra.Livestock.Integrations.Luis;
using Defra.Livestock.Integrations.Luis.Export;
using Defra.Livestock.Messaging.Correlation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

/// <summary>
/// The worker's schedule and settings, with the lock and LUIS stubbed. The lock itself is tested on Postgres in
/// <c>LuisPollLockTests</c>.
/// </summary>
public sealed class LuisExportWorkerTests : IAsyncDisposable
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    private readonly Mock<ILuisClient> client = new();
    private readonly Mock<ILuisPollLock> pollLock = new();
    private readonly ServiceProvider provider;

    public LuisExportWorkerTests()
    {
        pollLock.Setup(l => l.TryAcquireAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());

        var services = new ServiceCollection();
        services.AddScoped(_ => pollLock.Object);
        services.AddScoped(_ => new LuisExportPoller(
            client.Object,
            Mock.Of<ILuisImportQueue>(),
            Options.Create(new LuisApiOptions()),
            Options.Create(new LuisQueueOptions()),
            NullLogger<LuisExportPoller>.Instance));
        provider = services.BuildServiceProvider();
    }

    [Fact]
    public async Task TheWorker_DownloadsOnStartUp_AndStopsCleanlyWhileWaitingForTheNextRun()
    {
        var downloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Setup(c => c.ExportAsync(It.IsAny<CancellationToken>()))
            .Callback(() => downloaded.TrySetResult())
            .ReturnsAsync(new LuisExportResponse { Tags = [], Further = false });
        var worker = Worker(new LuisApiOptions { BaseUrl = "https://luis.example" }, "q.fifo");

        await worker.StartAsync(TestContext.Current.CancellationToken);
        await downloaded.Task.WaitAsync(Deadline, TestContext.Current.CancellationToken);
        await worker.StopAsync(TestContext.Current.CancellationToken);

        worker.ExecuteTask!.IsCompletedSuccessfully.ShouldBeTrue();
        client.Verify(c => c.ExportAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(false, "https://luis.example", "q.fifo")]
    [InlineData(true, "", "q.fifo")]
    [InlineData(true, "https://luis.example", "")]
    public async Task TheWorker_WhenTurnedOffOrNotSetUp_DoesNotDownload(bool enabled, string baseUrl, string queueUrl)
    {
        var worker = Worker(new LuisApiOptions { EnablePoller = enabled, BaseUrl = baseUrl }, queueUrl);

        await worker.StartAsync(TestContext.Current.CancellationToken);
        await worker.ExecuteTask!.WaitAsync(Deadline, TestContext.Current.CancellationToken);
        await worker.StopAsync(TestContext.Current.CancellationToken);

        worker.ExecuteTask.IsCompletedSuccessfully.ShouldBeTrue();
        pollLock.Verify(l => l.TryAcquireAsync(It.IsAny<CancellationToken>()), Times.Never);
        client.Verify(c => c.ExportAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RunOnceAsync_WhenStoppedMidDownload_ReturnsNothing()
    {
        using var stopping = new CancellationTokenSource();
        client.Setup(c => c.ExportAsync(It.IsAny<CancellationToken>()))
            .Returns<CancellationToken>(async ct =>
            {
                await stopping.CancelAsync();
                ct.ThrowIfCancellationRequested();
                return new LuisExportResponse();
            });

        var run = await Worker(new LuisApiOptions { BaseUrl = "https://luis.example" }, "q.fifo").RunOnceAsync(stopping.Token);

        run.ShouldBeNull();
    }

    [Fact]
    public async Task RunOnceAsync_ClearsTheCorrelationIdItSetForTheRun()
    {
        string? during = null;
        client.Setup(c => c.ExportAsync(It.IsAny<CancellationToken>()))
            .Callback(() => during = CorrelationIdContext.Value)
            .ReturnsAsync(new LuisExportResponse { Tags = [], Further = false });

        await Worker(new LuisApiOptions { BaseUrl = "https://luis.example" }, "q.fifo").RunOnceAsync(TestContext.Current.CancellationToken);

        during.ShouldNotBeNullOrWhiteSpace();
        CorrelationIdContext.Value.ShouldBeNull();
    }

    public ValueTask DisposeAsync() => provider.DisposeAsync();

    private LuisExportWorker Worker(LuisApiOptions api, string queueUrl) => new(
        provider.GetRequiredService<IServiceScopeFactory>(),
        Options.Create(api),
        Options.Create(new LuisQueueOptions { QueueUrl = queueUrl }),
        TimeProvider.System,
        NullLogger<LuisExportWorker>.Instance);
}
