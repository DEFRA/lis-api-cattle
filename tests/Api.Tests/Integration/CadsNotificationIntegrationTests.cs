// <copyright file="CadsNotificationIntegrationTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using System.Globalization;
using System.Net;
using System.Text.Json;
using Amazon.SimpleNotificationService;
using Amazon.SQS;
using AWS.Messaging;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Messaging;
using Defra.Livestock.Api.Tests.Upstream;
using Defra.Livestock.Integrations.Cads;
using Defra.Livestock.Messaging.Contracts;
using Defra.Livestock.Messaging.Correlation;
using Defra.Livestock.Sdk.Strategies.Operations.Http.Rest.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

/// <summary>
/// A cattle event published by the API to the cattle events topic reaches CADS: SNS fans it out to the CADS
/// notification queue, the message bus unwraps it, and <see cref="CadsClient"/> posts it to a CADS stub. Wired as the
/// API wires it, against SNS and SQS in LocalStack.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CadsNotificationIntegrationTests(LocalStackFixture localStack) : IClassFixture<LocalStackFixture>
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task APublishedBirthIsPostedToCadsWithItsIdempotencyKeyAndCorrelationId()
    {
        // Arrange
        var (queueUrl, _) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 30, maxReceiveCount: 5);
        var topicArn = await localStack.CreateTopicSubscribedToAsync(queueUrl);
        var cads = new StubHttpMessageHandler().RespondWith(HttpStatusCode.Accepted);
        using var host = await StartHostAsync(topicArn, queueUrl, cads);
        var births = Births();

        // Act
        await PublishAsync(host, births, "corr-cads");

        // Assert
        await WaitUntilAsync(() => Task.FromResult(cads.Requests.Count > 0));
        var request = Assert.Single(cads.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/cads/api/v1/births", request.RequestUri!.AbsolutePath);
        Assert.Equal([births.SubmissionId.ToString()], request.Headers.GetValues(CadsClient.IdempotencyKeyHeader));
        Assert.Equal(["corr-cads"], request.Headers.GetValues(CorrelationIdContext.HeaderName));
        Assert.Equal("Basic", request.Headers.Authorization!.Scheme);

        using var body = JsonDocument.Parse(Assert.Single(cads.RequestBodies)!);
        Assert.Equal(births.SubmissionId, body.RootElement.GetProperty("submissionId").GetGuid());
        Assert.Equal("UK123456100001", body.RootElement.GetProperty("births")[0].GetProperty("earTag").GetString());

        await WaitUntilAsync(async () => await localStack.CountMessagesAsync(queueUrl) == 0);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task WhenCadsIsUnavailable_TheNotificationIsRetriedUntilCadsTakesIt()
    {
        // Arrange
        var (queueUrl, deadLetterQueueUrl) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 6, maxReceiveCount: 5);
        var topicArn = await localStack.CreateTopicSubscribedToAsync(queueUrl);
        var cads = new StubHttpMessageHandler()
            .RespondWith(HttpStatusCode.ServiceUnavailable)
            .RespondWith(HttpStatusCode.Accepted);
        using var host = await StartHostAsync(topicArn, queueUrl, cads, visibilityTimeoutSeconds: 6);

        // Act
        await PublishAsync(host, new MovesRecorded
        {
            SubmissionId = Guid.NewGuid(),
            Cph = "10/081/1234",
            Direction = MovesRecorded.Off,
            RecordedAt = DateTimeOffset.UtcNow,
            Moves = [new RecordedMove("UK123456100001", new DateOnly(2026, 11, 1))],
        });

        // Assert
        await WaitUntilAsync(async () => cads.Requests.Count == 2 && await localStack.CountMessagesAsync(queueUrl) == 0);
        Assert.All(cads.Requests, r => Assert.Equal("/cads/api/v1/moves", r.RequestUri!.AbsolutePath));
        Assert.Equal(0, await localStack.CountMessagesAsync(deadLetterQueueUrl));

        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    private static BirthsRecorded Births() => new()
    {
        SubmissionId = Guid.NewGuid(),
        Cph = "10/081/1234",
        RecordedAt = DateTimeOffset.UtcNow,
        Births = [new RecordedBirth("UK123456100001", new DateOnly(2026, 2, 1), "female", "AA", "UK123456000002", null, null)],
    };

    private static async Task PublishAsync<TEvent>(IHost host, TEvent cattleEvent, string? correlationId = null)
        where TEvent : class
    {
        CorrelationIdContext.Value = correlationId;
        try
        {
            await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(cattleEvent, TestContext.Current.CancellationToken);
        }
        finally
        {
            CorrelationIdContext.Value = null;
        }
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

    private async Task<IHost> StartHostAsync(string topicArn, string queueUrl, StubHttpMessageHandler cads, int visibilityTimeoutSeconds = 30)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AWS:Region"] = "eu-west-2",
            ["AWS:WaitTimeSeconds"] = "1",
            ["AWS:CattleEventsTopicArn"] = topicArn,
            ["AWS:Queues:Registration:EnableConsumer"] = "false",
            ["AWS:Queues:Move:EnableConsumer"] = "false",
            ["CadsNotifications:QueueUrl"] = queueUrl,
            ["CadsNotifications:WaitTimeSeconds"] = "1",
            ["CadsNotifications:VisibilityTimeoutSeconds"] = visibilityTimeoutSeconds.ToString(CultureInfo.InvariantCulture),
            ["CadsApi:BaseUrl"] = "http://cads.test/cads/",
            ["CadsApi:ClientId"] = "cads-client",
            ["CadsApi:ClientSecret"] = "cads-passphrase",
            ["CadsApi:CircuitBreakerConsecutiveFailureThreshold"] = "5",
        });

        // As Program wires it: the REST client first, then the bus and the CADS integration.
        builder.Services.AddHttpClient<IRestHttpClient, RestHttpClient>().ConfigurePrimaryHttpMessageHandler(() => cads);
        builder.Services.AddAwsMessagingServices(builder.Configuration);
        builder.Services.AddCadsIntegration(builder.Configuration);

        // Only the CADS notifications are under test: drop the validation consumer and talk to LocalStack.
        foreach (var descriptor in builder.Services.Where(d => d.ImplementationType == typeof(SubmissionValidationBackgroundService)).ToList())
        {
            builder.Services.Remove(descriptor);
        }

        builder.Services.AddSingleton<IAmazonSQS>(_ => localStack.CreateClient());
        builder.Services.AddSingleton<IAmazonSimpleNotificationService>(_ => localStack.CreateSnsClient());

        var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        return host;
    }
}
