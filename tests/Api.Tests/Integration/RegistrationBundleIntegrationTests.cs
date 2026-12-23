// <copyright file="RegistrationBundleIntegrationTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using System.Collections.Concurrent;
using System.Globalization;
using Amazon.SQS;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Messaging;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Api.Services;
using Defra.Livestock.Api.Tests.Messaging;
using Defra.Livestock.Api.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using RegistrationBundleHandler = Defra.Livestock.Api.Messaging.Registration.RegistrationBundleHandler;

/// <summary>
/// The whole LREG-925 path: the publisher puts a bundle on LocalStack SQS, the message bus delivers it, and the
/// handler stores it in Postgres. Sending the births to CTS is covered by <see cref="CtsIntegrationTests"/>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RegistrationBundleIntegrationTests(PostgresFixture postgres, LocalStackFixture localStack)
    : IClassFixture<PostgresFixture>, IClassFixture<LocalStackFixture>
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task ABundleIsQueuedAndStoredWithAPendingAnimalRecordPerAnimal()
    {
        var (queueUrl, _) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 30, maxReceiveCount: 5);
        var message = RegistrationBundleHandlerTests.Message(animals: 2);

        await PublishAndDrainAsync(queueUrl, message);

        var stored = await LoadAsync(message.SubmissionId);
        stored.Status.ShouldBe(Statuses.Submitted);
        stored.CorrelationId.ShouldBe("corr-925");
        stored.Animals.Count.ShouldBe(2);

        var records = await LoadAnimalRecordsAsync(message.SubmissionId);
        records.Select(r => r.SubmissionAnimalId).Order().ShouldBe(stored.Animals.Select(a => a.Id).Order());
        foreach (var r in records)
        {
            r.StatusId.ShouldBe(AnimalStatus.NewId);
            r.CtsStatus.ShouldBe(CtsStatuses.Pending);
        }

        (await localStack.CountMessagesAsync(queueUrl)).ShouldBe(0);
    }

    [Fact]
    public async Task TwoInstancesWithRedeliveredMessages_StoreEachBundleExactlyOnce()
    {
        var (queueUrl, _) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 6, maxReceiveCount: 5);
        var messages = Enumerable.Range(0, 8).Select(_ => RegistrationBundleHandlerTests.Message()).ToList();

        // Every bundle is on the queue twice, as SQS's at-least-once delivery allows, and two instances consume it.
        using var first = await StartBusAsync(queueUrl, visibilityTimeoutSeconds: 6);
        using var second = await StartBusAsync(queueUrl, visibilityTimeoutSeconds: 6);
        foreach (var message in messages.Concat(messages))
        {
            await PublishAsync(first, message);
        }

        await WaitUntilAsync(async () => await localStack.CountMessagesAsync(queueUrl) == 0);
        await first.StopAsync(TestContext.Current.CancellationToken);
        await second.StopAsync(TestContext.Current.CancellationToken);

        await using var db = postgres.CreateDbContext();
        var ids = messages.Select(m => m.SubmissionId).ToList();
        (await db.Set<Submission>().CountAsync(s => ids.Contains(s.Reference), TestContext.Current.CancellationToken)).ShouldBe(messages.Count);
        (await db.Set<Animal>().CountAsync(a => ids.Contains(a.Submission!.Reference), TestContext.Current.CancellationToken)).ShouldBe(messages.Count);
        (await localStack.CountMessagesAsync(queueUrl)).ShouldBe(0);
    }

    [Fact]
    public async Task TwoDeliveriesOfOneBundleRacing_StoreItOnce()
    {
        var message = RegistrationBundleHandlerTests.Message();

        var outcomes = await Task.WhenAll(HandleAsync(message), HandleAsync(message));

        outcomes.ShouldContain(RegistrationBundleOutcome.Stored);
        outcomes.ShouldContain(RegistrationBundleOutcome.AlreadyStored);
        await using var db = postgres.CreateDbContext();
        (await db.Set<Animal>().CountAsync(a => a.Submission!.Reference == message.SubmissionId, TestContext.Current.CancellationToken)).ShouldBe(1);
    }

    [Fact]
    public async Task AMessageThatKeepsFailing_MovesToTheDeadLetterQueue()
    {
        var (queueUrl, deadLetterQueueUrl) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 6, maxReceiveCount: 2);
        using var host = await StartBusAsync(queueUrl, visibilityTimeoutSeconds: 6);
        using (var sqs = localStack.CreateClient())
        {
            await sqs.SendMessageAsync(queueUrl, "{\"not\":\"a bundle\"}", TestContext.Current.CancellationToken);
        }

        await WaitUntilAsync(async () => await localStack.CountMessagesAsync(deadLetterQueueUrl) == 1);
        (await localStack.CountMessagesAsync(queueUrl)).ShouldBe(0);

        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ABundleReusingAnAllocatedEarTag_GetsNoNewRecordForThatAnimal()
    {
        var first = RegistrationBundleHandlerTests.Message();
        await HandleAsync(first);

        var second = RegistrationBundleHandlerTests.Message(animals: 2);
        second.Bundle.Animals[0].EarTag = first.Bundle.Animals[0].EarTag;
        await HandleAsync(second);

        var records = await LoadAnimalRecordsAsync(second.SubmissionId);
        var record = records.ShouldHaveSingleItem();
        record.EarTag.ShouldBe(CtsFormat.EarTag(second.Bundle.Animals[1].EarTag));
        var reused = (await LoadAsync(second.SubmissionId)).Animals.Single(a => a.Id != record.SubmissionAnimalId);
        reused.Status.ShouldBe(Statuses.Error);
        reused.Errors.ShouldHaveSingleItem().ErrorCode.ShouldBe(ValidationRuleCodes.Ctws192);
    }

    [Fact]
    public async Task AReceivedBundleMarksItsNewEarTagAsUsed_AndTheTriggerRecordsTheChangeOnce()
    {
        var message = RegistrationBundleHandlerTests.Message();
        var earTag = new EarTag(message.Bundle.Animals[0].EarTag, message.Bundle.Holding.Cph);
        await using (var db = postgres.CreateDbContext())
        {
            db.Set<EarTag>().Add(earTag);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await HandleAsync(message);
        await HandleAsync(message);

        await using var check = postgres.CreateDbContext();
        var stored = await check.Set<EarTag>().SingleAsync(t => t.Id == earTag.Id, TestContext.Current.CancellationToken);
        stored.Status.ShouldBe(EarTagStatus.Used);

        var changes = await check.Database
            .SqlQuery<string>($"select changed_by as \"Value\" from eartag.eartag_history where eartag_id = {earTag.Id} and previous_status = 1 and status = 3")
            .ToListAsync(TestContext.Current.CancellationToken);
        changes.ShouldHaveSingleItem().ShouldBe("test user");
    }

    [Fact]
    public async Task TwoBundlesRacingForOneEarTag_CreateOneRecordForIt()
    {
        var first = RegistrationBundleHandlerTests.Message();
        var second = RegistrationBundleHandlerTests.Message();
        second.Bundle.Animals[0].EarTag = first.Bundle.Animals[0].EarTag;

        // The bundle that loses the race fails on the unique ear tag and is left on the queue; its redelivery then
        // finds the tag allocated.
        var failed = new ConcurrentBag<RegistrationBundleMessage>();
        await Task.WhenAll(new[] { first, second }.Select(async m =>
        {
            try
            {
                await HandleAsync(m);
            }
            catch (DbUpdateException)
            {
                failed.Add(m);
            }
        }));

        foreach (var redelivered in failed)
        {
            await HandleAsync(redelivered);
        }

        await using var db = postgres.CreateDbContext();
        var earTag = CtsFormat.EarTag(first.Bundle.Animals[0].EarTag);
        var record = await db.Set<Animal>().Include(a => a.Submission).SingleAsync(a => a.EarTag == earTag, TestContext.Current.CancellationToken);
        new[] { first.SubmissionId, second.SubmissionId }.ShouldContain(record.Submission!.Reference);
        (await db.Set<Submission>().CountAsync(s => s.Reference == first.SubmissionId || s.Reference == second.SubmissionId, TestContext.Current.CancellationToken)).ShouldBe(2);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var until = DateTime.UtcNow + Deadline;
        while (!await condition())
        {
            if (DateTime.UtcNow > until)
            {
                throw new ShouldAssertException($"The condition was not met within {Deadline.TotalSeconds} seconds.");
            }

            await Task.Delay(250, TestContext.Current.CancellationToken);
        }
    }

    private static async Task PublishAsync(IHost host, RegistrationBundleMessage message)
    {
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IRegistrationBundlePublisher>()
            .PublishAsync(message, TestContext.Current.CancellationToken);
    }

    private static RegistrationBundleHandler CreateHandler(DbContext db) =>
        new(db, TimeProvider.System, NullLogger<RegistrationBundleHandler>.Instance);

    private async Task<RegistrationBundleOutcome> HandleAsync(RegistrationBundleMessage message)
    {
        await using var db = postgres.CreateRetryingDbContext();
        return await CreateHandler(db).HandleAsync(message, TestContext.Current.CancellationToken);
    }

    private async Task<Submission> LoadAsync(Guid id)
    {
        await using var db = postgres.CreateDbContext();
        return await db.Set<Submission>()
            .Include(s => s.Animals).ThenInclude(a => a.Errors)
            .AsSplitQuery()
            .SingleAsync(s => s.Reference == id, TestContext.Current.CancellationToken);
    }

    private async Task<List<Animal>> LoadAnimalRecordsAsync(Guid submissionId)
    {
        await using var db = postgres.CreateDbContext();
        return await db.Set<Animal>()
            .Include(a => a.Errors)
            .Where(a => a.Submission!.Reference == submissionId)
            .AsSplitQuery()
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    private async Task PublishAndDrainAsync(string queueUrl, RegistrationBundleMessage message)
    {
        using var host = await StartBusAsync(queueUrl, visibilityTimeoutSeconds: 30);
        await PublishAsync(host, message);
        await WaitUntilAsync(async () => await localStack.CountMessagesAsync(queueUrl) == 0);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    // The registration queue on the shared message bus, wired exactly as the API wires it, with the handler storing in
    // the test database.
    private async Task<IHost> StartBusAsync(string queueUrl, int visibilityTimeoutSeconds)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AWS:Region"] = "eu-west-2",
            ["AWS:WaitTimeSeconds"] = "1",
            ["AWS:Queues:Registration:QueueUrl"] = queueUrl,
            ["AWS:Queues:Registration:VisibilityTimeoutSeconds"] = visibilityTimeoutSeconds.ToString(CultureInfo.InvariantCulture),
            ["AWS:Queues:Move:EnableConsumer"] = "false",
        });

        builder.Services.AddAwsMessagingServices(builder.Configuration);
        builder.Services.AddSingleton<IAmazonSQS>(_ => localStack.CreateClient());
        builder.Services.AddScoped<DbContext>(_ => postgres.CreateRetryingDbContext());
        builder.Services.AddScoped<IRegistrationBundleHandler>(sp => CreateHandler(sp.GetRequiredService<DbContext>()));

        var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        return host;
    }
}
