// <copyright file="CtsMessageBusIntegrationTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using System.Globalization;
using Amazon.SimpleNotificationService;
using Amazon.SQS;
using AWS.Messaging;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Messaging;
using Defra.Livestock.Api.Messaging.Events;
using Defra.Livestock.Api.Tests.Messaging;
using Defra.Livestock.Integrations.Cts;
using Defra.Livestock.Integrations.Cts.Data;
using Defra.Livestock.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using RegistrationBundleHandler = Defra.Livestock.Api.Messaging.Registration.RegistrationBundleHandler;

/// <summary>
/// The CTS integration wired as the API wires it (<see cref="CtsServiceCollectionExtensions.AddCtsIntegration"/>), on
/// LocalStack SQS: the API's event publisher hands the births to the CTS subscriber, which queues them; the consumer
/// sends them to the CTS fake, then fetches the results with delayed messages until CTS has answered, and records the
/// answers on the animals.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CtsMessageBusIntegrationTests(PostgresFixture postgres, LocalStackFixture localStack)
    : IClassFixture<PostgresFixture>, IClassFixture<LocalStackFixture>
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task RecordedBirths_AreQueuedSentFetchedLaterAndRecordedOnTheAnimals()
    {
        var (queueUrl, deadLetterQueueUrl) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 30, maxReceiveCount: 5);
        var registration = RegistrationBundleHandlerTests.Message(animals: 2);
        await using (var db = postgres.CreateRetryingDbContext())
        {
            await new RegistrationBundleHandler(db, TimeProvider.System, NullLogger<RegistrationBundleHandler>.Instance)
                .HandleAsync(registration, TestContext.Current.CancellationToken);
        }

        var cts = new CtsWebFake { RejectedEarTags = { CtsFormat.EarTag(registration.Bundle.Animals[1].EarTag)! } };
        using var host = await StartHostAsync(queueUrl, cts);

        await using (var scope = host.Services.CreateAsyncScope())
        await using (var db = postgres.CreateDbContext())
        {
            var publisher = new CattleEventPublisher(
                db,
                Mock.Of<IMessagePublisher>(),
                scope.ServiceProvider.GetServices<ICattleEventSubscriber>(),
                Options.Create(new AwsMessagingOptions()),
                NullLogger<CattleEventPublisher>.Instance);
            await publisher.PublishBirthsAsync(registration.SubmissionId, TestContext.Current.CancellationToken);
        }

        await WaitUntilAsync(async () => (await LoadRequestAsync(registration.SubmissionId))?.Status == CtsRequestStatuses.Complete);
        await host.StopAsync(TestContext.Current.CancellationToken);

        var request = (await LoadRequestAsync(registration.SubmissionId))!;
        Assert.Equal(2, cts.ResultPolls[request.ReceiptNumber!.Value]);
        Assert.Equal(1, cts.Sends[request.TxnId]);

        await using var check = postgres.CreateDbContext();
        var animals = await check.Set<Animal>().Where(a => a.SubmissionId == registration.SubmissionId)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(
            [CtsStatuses.Accepted, CtsStatuses.Rejected],
            registration.Bundle.Animals.Select(b => animals.Single(a => a.EarTag == CtsFormat.EarTag(b.EarTag)).CtsStatus));
        Assert.Equal(0, await localStack.CountMessagesAsync(queueUrl));
        Assert.Equal(0, await localStack.CountMessagesAsync(deadLetterQueueUrl));
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var until = DateTime.UtcNow + Deadline;
        while (!await condition())
        {
            if (DateTime.UtcNow > until)
            {
                Assert.Fail($"The condition was not met within {Deadline.TotalSeconds} seconds.");
            }

            await Task.Delay(250, TestContext.Current.CancellationToken);
        }
    }

    private CtsDbContext CreateCtsContext() => new(
        new DbContextOptionsBuilder<CtsDbContext>()
            .UseNpgsql(postgres.ConnectionString, npgsql => npgsql.EnableRetryOnFailure())
            .Options);

    private async Task<CtsRequest?> LoadRequestAsync(Guid submissionId)
    {
        await using var db = CreateCtsContext();
        return await db.Requests.SingleOrDefaultAsync(r => r.SubmissionId == submissionId, TestContext.Current.CancellationToken);
    }

    private async Task<IHost> StartHostAsync(string queueUrl, CtsWebFake cts)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AWS:Region"] = "eu-west-2",
            ["AWS:WaitTimeSeconds"] = "1",
            ["AWS:Queues:Registration:EnableConsumer"] = "false",
            ["AWS:Queues:Move:EnableConsumer"] = "false",
            ["CtsQueue:QueueUrl"] = queueUrl,
            ["CtsQueue:WaitTimeSeconds"] = "1",
            ["CtsQueue:VisibilityTimeoutSeconds"] = 30.ToString(CultureInfo.InvariantCulture),
            ["CtsQueue:ResultsPollDelaySeconds"] = "1",
        });

        // As Program wires it: the bus, then the CTS integration and the API's recorder.
        builder.Services.AddAwsMessagingServices(builder.Configuration);
        builder.Services.AddCtsIntegration(builder.Configuration);
        builder.Services.AddScoped<ICtsOutcomeRecorder>(_ => new CtsOutcomeRecorder(postgres.CreateRetryingDbContext(), TimeProvider.System, NullLogger<CtsOutcomeRecorder>.Instance));

        // The test database, the CTS fake and LocalStack stand in for the deployed services.
        foreach (var descriptor in builder.Services.Where(d => d.ImplementationType == typeof(SubmissionValidationBackgroundService)).ToList())
        {
            builder.Services.Remove(descriptor);
        }

        builder.Services.AddScoped(_ => CreateCtsContext());
        builder.Services.AddScoped<ICtsWebClient>(_ => cts.CreateClient());
        builder.Services.AddSingleton<IAmazonSQS>(_ => localStack.CreateClient());
        builder.Services.AddSingleton<IAmazonSimpleNotificationService>(_ => localStack.CreateSnsClient());

        var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        return host;
    }
}
