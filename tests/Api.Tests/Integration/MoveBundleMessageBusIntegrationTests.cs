// <copyright file="MoveBundleMessageBusIntegrationTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using System.Collections.Concurrent;
using System.Globalization;
using Amazon.SQS;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Messaging;
using Defra.Livestock.Api.Messaging.Events;
using Defra.Livestock.Api.Messaging.Move;
using Defra.Livestock.Api.Tests.Messaging;
using Defra.Livestock.Messaging.Correlation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;

/// <summary>
/// The move queue on the shared message bus (AWS.Messaging), against a real SQS in LocalStack, wired exactly as the
/// API wires it by <see cref="AwsMessagingConfiguration.AddAwsMessagingServices"/>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MoveBundleMessageBusIntegrationTests(LocalStackFixture localStack) : IClassFixture<LocalStackFixture>
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task APublishedBundleIsHandledWithItsCorrelationIdAndDeleted()
    {
        var (queueUrl, _) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 30, maxReceiveCount: 5);
        var handler = new RecordingMoveBundleHandler();
        using var host = await StartHostAsync(queueUrl, handler, visibilityTimeoutSeconds: 30);
        var message = MoveBundlePublisherTests.Message();
        message.CorrelationId = null;

        // The request's correlation ID travels on the envelope, not in the body.
        CorrelationIdContext.Value = "corr-spike";
        try
        {
            await using var scope = host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IMoveBundlePublisher>()
                .PublishAsync(message, TestContext.Current.CancellationToken);
        }
        finally
        {
            CorrelationIdContext.Value = null;
        }

        await WaitUntilAsync(() => handler.Handled.Count > 0 ? Task.FromResult(true) : Task.FromResult(false));
        var (handled, correlationId) = handler.Handled.ShouldHaveSingleItem();
        handled.SubmissionId.ShouldBe(message.SubmissionId);
        handled.Bundle.ClientReference.ShouldBe("MOV-1061");
        handled.Bundle.Animals.ShouldHaveSingleItem().DateOfMove.ShouldBe(new DateOnly(2026, 11, 1));
        correlationId.ShouldBe("corr-spike");
        await WaitUntilAsync(async () => await localStack.CountMessagesAsync(queueUrl) == 0);

        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ABundleThatKeepsFailing_IsRetriedThenMovesToTheDeadLetterQueue()
    {
        var (queueUrl, deadLetterQueueUrl) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 6, maxReceiveCount: 2);
        var handler = new RecordingMoveBundleHandler { Failure = new HttpRequestException("CTS is down") };
        using var host = await StartHostAsync(queueUrl, handler, visibilityTimeoutSeconds: 6);

        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMoveBundlePublisher>()
                .PublishAsync(MoveBundlePublisherTests.Message(), TestContext.Current.CancellationToken);
        }

        await WaitUntilAsync(async () => await localStack.CountMessagesAsync(deadLetterQueueUrl) == 1);
        (handler.Attempts >= 2).ShouldBeTrue($"Expected at least 2 attempts before the dead-letter queue, saw {handler.Attempts}.");
        (await localStack.CountMessagesAsync(queueUrl)).ShouldBe(0);

        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AMessageThatIsNotAnEnvelope_NeverReachesTheHandlerAndMovesToTheDeadLetterQueue()
    {
        var (queueUrl, deadLetterQueueUrl) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 6, maxReceiveCount: 2);
        var handler = new RecordingMoveBundleHandler();
        using var host = await StartHostAsync(queueUrl, handler, visibilityTimeoutSeconds: 6);

        using (var sqs = localStack.CreateClient())
        {
            await sqs.SendMessageAsync(queueUrl, "{\"not\":\"a bundle\"}", TestContext.Current.CancellationToken);
        }

        await WaitUntilAsync(async () => await localStack.CountMessagesAsync(deadLetterQueueUrl) == 1);
        handler.Attempts.ShouldBe(0);

        await host.StopAsync(TestContext.Current.CancellationToken);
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

    private async Task<IHost> StartHostAsync(string queueUrl, RecordingMoveBundleHandler handler, int visibilityTimeoutSeconds)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AWS:Region"] = "eu-west-2",
            ["AWS:WaitTimeSeconds"] = "1",
            ["AWS:Queues:Move:QueueUrl"] = queueUrl,
            ["AWS:Queues:Move:VisibilityTimeoutSeconds"] = visibilityTimeoutSeconds.ToString(CultureInfo.InvariantCulture),
            ["AWS:Queues:Registration:EnableConsumer"] = "false",
        });

        builder.Services.AddAwsMessagingServices(builder.Configuration);

        // Only the move queue is under test: drop the other consumers, talk to LocalStack, record what is handled, and
        // publish no cattle events (there is no database here to build them from).
        builder.Services.AddSingleton<IAmazonSQS>(_ => localStack.CreateClient());
        builder.Services.AddSingleton<IMoveBundleHandler>(handler);
        builder.Services.AddSingleton(Mock.Of<ICattleEventPublisher>());

        var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        return host;
    }

    private sealed class RecordingMoveBundleHandler : IMoveBundleHandler
    {
        private int attempts;

        public Exception? Failure { get; init; }

        public int Attempts => attempts;

        public ConcurrentQueue<(MoveBundleMessage Message, string? CorrelationId)> Handled { get; } = new();

        public Task<MoveBundleOutcome> HandleAsync(MoveBundleMessage message, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref attempts);
            if (Failure != null)
            {
                throw Failure;
            }

            Handled.Enqueue((message, CorrelationIdContext.Value));
            return Task.FromResult(MoveBundleOutcome.Applied);
        }
    }
}
