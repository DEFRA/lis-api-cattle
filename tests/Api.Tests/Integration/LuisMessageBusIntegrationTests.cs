// <copyright file="LuisMessageBusIntegrationTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using System.Collections.Concurrent;
using Amazon.SimpleNotificationService;
using Amazon.SQS;
using Amazon.SQS.Model;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Luis;
using Defra.Livestock.Api.Tests.Luis;
using Defra.Livestock.Integrations.Luis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The LUIS integration wired as the API wires it (<see cref="LuisServiceCollectionExtensions.AddLuisIntegration"/>), on a
/// LocalStack FIFO queue: queued pages reach the importer one at a time, in the order they were queued.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LuisMessageBusIntegrationTests(PostgresFixture postgres, LocalStackFixture localStack)
    : IClassFixture<PostgresFixture>, IClassFixture<LocalStackFixture>
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task QueuedPages_AreImportedInTheOrderTheyWereQueued()
    {
        var queueUrl = await CreateFifoQueueAsync();
        var tag = LuisSamples.NewTag();
        var imported = new ConcurrentQueue<ImportLuisTags>();
        using var host = await StartHostAsync(queueUrl, imported);

        // A page adds the tag and a later page cancels it: imported out of order, the cancel would be rejected.
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var queue = scope.ServiceProvider.GetRequiredService<ILuisImportQueue>();
            await queue.SendAsync(LuisSamples.Message(LuisSamples.Record(tag, 1)) with { ExportIds = [1] }, TestContext.Current.CancellationToken);
            await queue.SendAsync(LuisSamples.Message(LuisSamples.Record(tag, 2)) with { ExportIds = [2] }, TestContext.Current.CancellationToken);
            await queue.SendAsync(LuisSamples.Message(LuisSamples.Record(tag, 1, "Cancelled")) with { ExportIds = [3] }, TestContext.Current.CancellationToken);
        }

        await WaitUntilAsync(() => imported.Count == 3);
        await host.StopAsync(TestContext.Current.CancellationToken);

        imported.Select(m => m.ExportIds[0]).ShouldBe([1, 2, 3]);
        await using var db = postgres.CreateDbContext();
        var stored = await db.Set<EarTag>().Include(t => t.Pieces).SingleAsync(t => t.Tag == tag, TestContext.Current.CancellationToken);
        stored.Status.ShouldBe(EarTagStatus.Cancelled);
        stored.Pieces.Count.ShouldBe(2);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var until = DateTime.UtcNow + Deadline;
        while (!condition())
        {
            if (DateTime.UtcNow > until)
            {
                throw new ShouldAssertException($"The condition was not met within {Deadline.TotalSeconds} seconds.");
            }

            await Task.Delay(250, TestContext.Current.CancellationToken);
        }
    }

    private async Task<string> CreateFifoQueueAsync()
    {
        using var sqs = localStack.CreateClient();
        var queue = await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = $"lis_cattle_luis_import_{Guid.NewGuid():N}.fifo",
            Attributes = new Dictionary<string, string> { ["FifoQueue"] = "true", ["VisibilityTimeout"] = "30" },
        });
        return queue.QueueUrl;
    }

    private async Task<IHost> StartHostAsync(string queueUrl, ConcurrentQueue<ImportLuisTags> imported)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AWS:Region"] = "eu-west-2",
            ["AWS:Queues:Registration:EnableConsumer"] = "false",
            ["AWS:Queues:Move:EnableConsumer"] = "false",
            ["LuisQueue:QueueUrl"] = queueUrl,
            ["LuisQueue:WaitTimeSeconds"] = "1",
            ["LuisQueue:VisibilityTimeoutSeconds"] = "30",
        });

        // As Program wires it: the bus, then the LUIS integration and the API's importer. LuisApi:BaseUrl is not set,
        // so the worker downloads nothing.
        builder.Services.AddAwsMessagingServices(builder.Configuration);
        builder.Services.AddLuisIntegration(builder.Configuration);
        builder.Services.AddScoped<ILuisTagImporter>(_ => new RecordingImporter(
            new LuisTagImporter(postgres.CreateRetryingDbContext(), NullLogger<LuisTagImporter>.Instance),
            imported));

        builder.Services.AddSingleton<IAmazonSQS>(_ => localStack.CreateClient());
        builder.Services.AddSingleton<IAmazonSimpleNotificationService>(_ => localStack.CreateSnsClient());

        var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        return host;
    }

    private sealed class RecordingImporter(ILuisTagImporter inner, ConcurrentQueue<ImportLuisTags> imported) : ILuisTagImporter
    {
        public async Task<LuisImportSummary> ImportAsync(ImportLuisTags message, CancellationToken cancellationToken)
        {
            var summary = await inner.ImportAsync(message, cancellationToken);
            imported.Enqueue(message);
            return summary;
        }
    }
}
