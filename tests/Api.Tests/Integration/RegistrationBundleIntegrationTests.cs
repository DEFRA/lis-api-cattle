// <copyright file="RegistrationBundleIntegrationTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Amazon.SQS;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Data.Locking;
using Defra.Livestock.Api.Messaging;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Api.Models;
using Defra.Livestock.Api.Services;
using Defra.Livestock.Api.Tests.Messaging;
using Defra.Livestock.Api.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RegistrationBundleHandler = Defra.Livestock.Api.Messaging.Registration.RegistrationBundleHandler;

/// <summary>
/// The whole LREG-925 path: the publisher puts a bundle on LocalStack SQS, the message bus delivers it, and the
/// handler stores it in Postgres and sends it through <see cref="CtsWebClient"/> to an in-process CTS fake that
/// speaks the same TransferDataHex protocol as lis-fake-service's <c>/cts_ws</c>. Then the LREG-926 path: the CTS
/// polling job fetches the bundle's validation results by receipt until it completes.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RegistrationBundleIntegrationTests(PostgresFixture postgres, LocalStackFixture localStack)
    : IClassFixture<PostgresFixture>, IClassFixture<LocalStackFixture>
{
    private const string DthUser = "integration-dth";
    private const string DthSecretValue = "integration-dth-secret";
    private const string CtsOnlineUser = "int-cts";
    private const string CtsOnlineSecretValue = "int-cts-secret";

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task ABundleIsQueuedStoredSentToCtsAndItsReceiptStored()
    {
        var (queueUrl, _) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 30, maxReceiveCount: 5);
        var cts = new CtsWebFake();
        var message = RegistrationBundleHandlerTests.Message(animals: 2);

        await PublishAndDrainAsync(queueUrl, cts, message);

        await using var db = postgres.CreateDbContext();
        var stored = await db.Set<Submission>().Include(s => s.Animals).Include(s => s.CtsRequest)
            .SingleAsync(s => s.Id == message.SubmissionId, TestContext.Current.CancellationToken);
        Assert.Equal(Statuses.Submitted, stored.Status);
        Assert.Equal("corr-925", stored.CorrelationId);
        Assert.Equal(2, stored.Animals.Count);
        Assert.NotNull(stored.CtsReceiptNumber);
        Assert.NotNull(stored.CtsSentAt);
        Assert.NotNull(stored.CtsRequest);
        Assert.Equal(stored.CtsReceiptNumber, stored.CtsRequest.ReceiptNumber);
        Assert.DoesNotContain(CtsOnlineSecretValue, stored.CtsRequest.Payload, StringComparison.Ordinal);

        Assert.Equal(1, cts.Sends[message.SubmissionId.ToString()]);
        Assert.Equal("corr-925", Assert.Single(cts.CorrelationIds));
        Assert.Equal(0, await localStack.CountMessagesAsync(queueUrl));
    }

    [Fact]
    public async Task TwoInstancesWithRedeliveredMessages_StoreAndSendEachBundleExactlyOnce()
    {
        var (queueUrl, _) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 6, maxReceiveCount: 5);
        var cts = new CtsWebFake { Delay = TimeSpan.FromMilliseconds(50) };
        var messages = Enumerable.Range(0, 8).Select(_ => RegistrationBundleHandlerTests.Message()).ToList();

        // Every bundle is on the queue twice, as SQS's at-least-once delivery allows, and two instances consume it.
        using var first = await StartBusAsync(queueUrl, cts, visibilityTimeoutSeconds: 6);
        using var second = await StartBusAsync(queueUrl, cts, visibilityTimeoutSeconds: 6);
        foreach (var message in messages.Concat(messages))
        {
            await PublishAsync(first, message);
        }

        await WaitUntilAsync(async () => await localStack.CountMessagesAsync(queueUrl) == 0);
        await first.StopAsync(TestContext.Current.CancellationToken);
        await second.StopAsync(TestContext.Current.CancellationToken);

        await using var db = postgres.CreateDbContext();
        var ids = messages.Select(m => m.SubmissionId).ToList();
        var stored = await db.Set<Submission>().Where(s => ids.Contains(s.Id)).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(messages.Count, stored.Count);
        Assert.All(stored, s => Assert.NotNull(s.CtsReceiptNumber));
        Assert.Equal(messages.Count, await db.Set<CtsRequest>().CountAsync(r => ids.Contains(r.SubmissionId), TestContext.Current.CancellationToken));
        Assert.Equal(messages.Count, cts.Sends.Count);
        Assert.All(cts.Sends.Values, count => Assert.Equal(1, count));
        Assert.Equal(0, await localStack.CountMessagesAsync(queueUrl));
    }

    [Fact]
    public async Task TwoDeliveriesOfOneBundleRacing_SendItToCtsOnce()
    {
        var cts = new CtsWebFake { Delay = TimeSpan.FromMilliseconds(200) };
        var message = RegistrationBundleHandlerTests.Message();

        var outcomes = await Task.WhenAll(HandleAsync(message, cts), HandleAsync(message, cts));

        Assert.Equal(1, cts.Sends[message.SubmissionId.ToString()]);
        Assert.Contains(RegistrationBundleOutcome.Sent, outcomes);
        Assert.Contains(RegistrationBundleOutcome.AlreadyHandled, outcomes);
    }

    [Fact]
    public async Task WhenCtsRejectsTheBundle_ItIsMarkedAsErroredAndTheMessageIsDeleted()
    {
        var (queueUrl, _) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 30, maxReceiveCount: 5);
        var cts = new CtsWebFake { Reject = ("CTWS808", "Request rejected - 'data' XML does not conform to the 'data' XSD") };
        var message = RegistrationBundleHandlerTests.Message();

        await PublishAndDrainAsync(queueUrl, cts, message);

        await using var db = postgres.CreateDbContext();
        var stored = await db.Set<Submission>().SingleAsync(s => s.Id == message.SubmissionId, TestContext.Current.CancellationToken);
        Assert.Equal(Statuses.Error, stored.Status);
        Assert.Equal("CTWS808", stored.ErrorCode);
        Assert.Null(stored.CtsReceiptNumber);
        Assert.Null(stored.CtsSentAt);
        Assert.Equal(0, await localStack.CountMessagesAsync(queueUrl));
    }

    [Fact]
    public async Task AMessageThatKeepsFailing_MovesToTheDeadLetterQueue()
    {
        var (queueUrl, deadLetterQueueUrl) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 6, maxReceiveCount: 2);
        using var host = await StartBusAsync(queueUrl, new CtsWebFake(), visibilityTimeoutSeconds: 6);
        using (var sqs = localStack.CreateClient())
        {
            await sqs.SendMessageAsync(queueUrl, "{\"not\":\"a bundle\"}", TestContext.Current.CancellationToken);
        }

        await WaitUntilAsync(async () => await localStack.CountMessagesAsync(deadLetterQueueUrl) == 1);
        Assert.Equal(0, await localStack.CountMessagesAsync(queueUrl));

        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ASentBundleIsPolledByReceiptUntilCtsHasProcessedEveryAnimal()
    {
        var (queueUrl, _) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 30, maxReceiveCount: 5);

        // CTS reports "not ready" first, then releases two more rows on each call; it rejects the second animal.
        var message = RegistrationBundleHandlerTests.Message(animals: 3);
        var cts = new CtsWebFake { RowsReleasedPerPoll = 2, RejectedEarTags = { CtsFormat.EarTag(message.Bundle.Animals[1].EarTag)! } };
        await PublishAndDrainAsync(queueUrl, cts, message);

        await PollAsync(cts);
        var notReady = await LoadAsync(message.SubmissionId);
        Assert.Equal(Statuses.Submitted, notReady.Status);
        Assert.NotNull(notReady.CtsLastPolledAt);
        Assert.All(notReady.Animals, a => Assert.Equal(Statuses.Submitted, a.Status));

        await PollAsync(cts);
        var partial = await LoadAsync(message.SubmissionId);
        Assert.Equal(Statuses.Submitted, partial.Status);
        Assert.Null(partial.CompletedAt);
        Assert.Equal([Statuses.Complete, Statuses.Error, Statuses.Submitted], CtsBirthRequestBuilder.OrderedAnimals(partial).Select(a => a.Status));

        await PollAsync(cts);
        var completed = await LoadAsync(message.SubmissionId);
        Assert.Equal(Statuses.CompleteWithErrors, completed.Status);
        Assert.NotNull(completed.CompletedAt);
        Assert.NotNull(completed.UpdatedAt);
        var rows = CtsBirthRequestBuilder.OrderedAnimals(completed);
        Assert.Equal([Statuses.Complete, Statuses.Error, Statuses.Complete], rows.Select(a => a.Status));
        Assert.Equal("CTWS014", Assert.Single(rows[1].Errors).ErrorCode);
        Assert.Equal(3, cts.ResultPolls[completed.CtsReceiptNumber!.Value]);
        Assert.All(cts.CorrelationIds, id => Assert.Equal("corr-925", id));

        // A completed bundle is not polled again.
        await PollAsync(cts);
        Assert.Equal(3, cts.ResultPolls[completed.CtsReceiptNumber.Value]);
        Assert.Single((await LoadAsync(message.SubmissionId)).Animals.SelectMany(a => a.Errors));
    }

    [Fact]
    public async Task AReceivedBundleCreatesAPendingAnimalRecordPerAnimal_AndCtsOutcomesAreRecordedOnThem()
    {
        var (queueUrl, _) = await localStack.CreateQueueAsync(visibilityTimeoutSeconds: 30, maxReceiveCount: 5);
        var message = RegistrationBundleHandlerTests.Message(animals: 2);
        var rejectedTag = CtsFormat.EarTag(message.Bundle.Animals[1].EarTag)!;
        var cts = new CtsWebFake { RejectedEarTags = { rejectedTag } };
        await PublishAndDrainAsync(queueUrl, cts, message);

        var pending = await LoadAnimalRecordsAsync(message.SubmissionId);
        Assert.Equal(2, pending.Count);
        Assert.All(pending, r => Assert.Equal(AnimalStatuses.Pending, r.Status));
        var submission = await LoadAsync(message.SubmissionId);
        Assert.Equal(
            submission.Animals.Select(a => a.Id).Order(),
            pending.Select(r => r.SubmissionAnimalId).Order());

        // The first poll is "not ready"; the second returns every row; the third must change nothing.
        await PollAsync(cts);
        await PollAsync(cts);
        await PollAsync(cts);

        var records = await LoadAnimalRecordsAsync(message.SubmissionId);
        Assert.Equal(AnimalStatuses.Registered, records.Single(r => r.EarTag != rejectedTag).Status);
        Assert.Empty(records.Single(r => r.EarTag != rejectedTag).Errors);
        var rejected = records.Single(r => r.EarTag == rejectedTag);
        Assert.Equal(AnimalStatuses.Error, rejected.Status);
        var error = Assert.Single(rejected.Errors);
        Assert.Equal(ValidationRuleCodes.Ctws014, error.ErrorCode);
        Assert.Equal(ValidationRuleCodes.GetDescription(ValidationRuleCodes.Ctws014), error.ErrorText);
        Assert.Equal(Animal.CtsErrorSource, error.Source);
    }

    [Fact]
    public async Task ABundleReusingAnAllocatedEarTag_GetsNoNewRecordForThatAnimal()
    {
        var cts = new CtsWebFake();
        var first = RegistrationBundleHandlerTests.Message();
        await HandleAsync(first, cts);

        var second = RegistrationBundleHandlerTests.Message(animals: 2);
        second.Bundle.Animals[0].EarTag = first.Bundle.Animals[0].EarTag;
        await HandleAsync(second, cts);

        var records = await LoadAnimalRecordsAsync(second.SubmissionId);
        var record = Assert.Single(records);
        Assert.Equal(CtsFormat.EarTag(second.Bundle.Animals[1].EarTag), record.EarTag);
        var reused = (await LoadAsync(second.SubmissionId)).Animals.Single(a => a.Id != record.SubmissionAnimalId);
        Assert.Equal(Statuses.Error, reused.Status);
        Assert.Equal(ValidationRuleCodes.Ctws192, Assert.Single(reused.Errors).ErrorCode);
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

        var cts = new CtsWebFake();
        await HandleAsync(message, cts);
        await HandleAsync(message, cts);

        await using var check = postgres.CreateDbContext();
        var stored = await check.Set<EarTag>().SingleAsync(t => t.Id == earTag.Id, TestContext.Current.CancellationToken);
        Assert.Equal(EarTagStatus.Used, stored.Status);

        var changes = await check.Database
            .SqlQuery<string>($"select changed_by as \"Value\" from eartag.eartag_history where eartag_id = {earTag.Id} and previous_status = 1 and status = 3")
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal("test user", Assert.Single(changes));
    }

    [Fact]
    public async Task TwoBundlesRacingForOneEarTag_CreateOneRecordForIt()
    {
        var cts = new CtsWebFake { Delay = TimeSpan.FromMilliseconds(50) };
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
                await HandleAsync(m, cts);
            }
            catch (DbUpdateException)
            {
                failed.Add(m);
            }
        }));

        foreach (var redelivered in failed)
        {
            await HandleAsync(redelivered, cts);
        }

        await using var db = postgres.CreateDbContext();
        var earTag = CtsFormat.EarTag(first.Bundle.Animals[0].EarTag);
        var record = await db.Set<Animal>().SingleAsync(a => a.EarTag == earTag, TestContext.Current.CancellationToken);
        Assert.Contains(record.SubmissionId, new[] { first.SubmissionId, second.SubmissionId });
        Assert.Equal(2, await db.Set<Submission>().CountAsync(s => s.Id == first.SubmissionId || s.Id == second.SubmissionId, TestContext.Current.CancellationToken));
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

    private static async Task PublishAsync(IHost host, RegistrationBundleMessage message)
    {
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IRegistrationBundlePublisher>()
            .PublishAsync(message, TestContext.Current.CancellationToken);
    }

    private static CtsWebClient CreateCtsClient(CtsWebFake cts) => new(
        new HttpClient(cts),
        Options.Create(new CtsWebOptions
        {
            Url = "http://cts.test/cts_ws/DefraDataTransferPublicNWSE.asmx",
            ServiceName = "DEFRA-CTWS-FULL-PROVING",
            DthUsername = DthUser,
            DthPassword = DthSecretValue,
            CtsOnlineUsername = CtsOnlineUser,
            CtsOnlinePassword = CtsOnlineSecretValue,
            RetryDelayMilliseconds = 0,
        }),
        NullLogger<CtsWebClient>.Instance);

    private static RegistrationBundleHandler CreateHandler(DbContext db, CtsWebFake cts) =>
        new(db, new PostgresSubmissionLocker(), CreateCtsClient(cts), TimeProvider.System, NullLogger<RegistrationBundleHandler>.Instance);

    private async Task<RegistrationBundleOutcome> HandleAsync(RegistrationBundleMessage message, CtsWebFake cts)
    {
        await using var db = postgres.CreateRetryingDbContext();
        return await CreateHandler(db, cts).HandleAsync(message, TestContext.Current.CancellationToken);
    }

    private async Task PollAsync(CtsWebFake cts)
    {
        await using var db = postgres.CreateRetryingDbContext();
        var poller = new CtsBundleProcessorService(
            db,
            new PostgresSubmissionBatchClaimer(),
            CreateCtsClient(cts),
            TimeProvider.System,
            Options.Create(new CtsPollingJobOptions { BatchSize = 50 }),
            NullLogger<CtsBundleProcessorService>.Instance);
        await poller.ProcessPendingBundlesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<Submission> LoadAsync(Guid id)
    {
        await using var db = postgres.CreateDbContext();
        return await db.Set<Submission>()
            .Include(s => s.Animals).ThenInclude(a => a.Errors)
            .AsSplitQuery()
            .SingleAsync(s => s.Id == id, TestContext.Current.CancellationToken);
    }

    private async Task<List<Animal>> LoadAnimalRecordsAsync(Guid submissionId)
    {
        await using var db = postgres.CreateDbContext();
        return await db.Set<Animal>()
            .Include(a => a.Errors)
            .Where(a => a.SubmissionId == submissionId)
            .AsSplitQuery()
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    private async Task PublishAndDrainAsync(string queueUrl, CtsWebFake cts, RegistrationBundleMessage message)
    {
        using var host = await StartBusAsync(queueUrl, cts, visibilityTimeoutSeconds: 30);
        await PublishAsync(host, message);
        await WaitUntilAsync(async () => await localStack.CountMessagesAsync(queueUrl) == 0);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    // The registration queue on the shared message bus, wired exactly as the API wires it, with the handler storing in
    // the test database and sending to the CTS fake.
    private async Task<IHost> StartBusAsync(string queueUrl, CtsWebFake cts, int visibilityTimeoutSeconds)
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
        foreach (var descriptor in builder.Services.Where(d => d.ImplementationType == typeof(SubmissionValidationBackgroundService)).ToList())
        {
            builder.Services.Remove(descriptor);
        }

        builder.Services.AddSingleton<IAmazonSQS>(_ => localStack.CreateClient());
        builder.Services.AddScoped<DbContext>(_ => postgres.CreateRetryingDbContext());
        builder.Services.AddScoped<IRegistrationBundleHandler>(sp => CreateHandler(sp.GetRequiredService<DbContext>(), cts));

        var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        return host;
    }

    /// <summary>
    /// Replays lis-fake-service's cts_ws behaviour that matters here: the TransferDataHex and CTS Online
    /// credentials are checked, a TxnId is accepted once (a resend gets CTWS807), and a receipt is returned. Asked
    /// for a receipt's results, it answers CTWS002 for an unknown receipt and CTWS806 on the first call, then returns
    /// <see cref="RowsReleasedPerPoll"/> more rows on each call, rejecting <see cref="RejectedEarTags"/> with CTWS014.
    /// </summary>
    private sealed class CtsWebFake : HttpMessageHandler
    {
        // Receipts are unique across fakes, as real CTS receipts are, because bundles from earlier tests stay in the
        // database and the polling job asks about them too.
        private static readonly System.Runtime.CompilerServices.StrongBox<long> NextReceipt = new(1000);

        private readonly ConcurrentDictionary<long, (string TxnId, List<(int RowNum, string EarTag)> Rows)> submissions = new();

        public ConcurrentDictionary<long, int> ResultPolls { get; } = new();

        public int RowsReleasedPerPoll { get; init; } = int.MaxValue;

        public HashSet<string> RejectedEarTags { get; } = new(StringComparer.Ordinal);

        public ConcurrentDictionary<string, int> Sends { get; } = new();

        public ConcurrentBag<string> CorrelationIds { get; } = [];

        public TimeSpan Delay { get; init; } = TimeSpan.Zero;

        public (string ExNum, string ExMsg)? Reject { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Headers.TryGetValues(TraceHeaders.CdpRequestId, out var correlation))
            {
                CorrelationIds.Add(correlation.Single());
            }

            var envelope = XElement.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var transfer = envelope.Descendants(CtsWebClient.DefraNamespace + "TransferDataHex").Single();
            if (transfer.Element(CtsWebClient.DefraNamespace + "username")?.Value != DthUser
                || transfer.Element(CtsWebClient.DefraNamespace + "password")?.Value != Md5(DthSecretValue))
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("<soap:Envelope xmlns:soap=\"http://schemas.xmlsoap.org/soap/envelope/\"><soap:Body><soap:Fault><faultcode>soap:Client</faultcode><faultstring>Authentication failed</faultstring></soap:Fault></soap:Body></soap:Envelope>") };
            }

            var regBirths = XElement.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(transfer.Element(CtsWebClient.DefraNamespace + "data")!.Value)));
            var user = regBirths.Element(regBirths.Name.Namespace + "Authentication")?.Element("CTS_OL_User");
            if (user?.Attribute("Usr")?.Value != CtsOnlineUser || user.Attribute("Pwd")?.Value != CtsOnlineSecretValue)
            {
                return Result("<SystemException ExNum=\"CTWS001\" ExMsg=\"Authentication failed\"/>");
            }

            await Task.Delay(Delay, cancellationToken);

            if (transfer.Element(CtsWebClient.DefraNamespace + "type")?.Value == CtsGetResultsRequestBuilder.BirthResultsOperation)
            {
                return BirthResults(long.Parse(regBirths.Element(CtsGetResultsRequestBuilder.Namespace + "Receipt")!.Attribute("Num")!.Value, System.Globalization.CultureInfo.InvariantCulture));
            }

            if (Reject is { } reject)
            {
                return Result($"<SystemException ExNum=\"{reject.ExNum}\" ExMsg=\"{reject.ExMsg}\"/>");
            }

            var txnId = regBirths.Element(CtsBirthRequestBuilder.Namespace + "Births")!.Attribute("TxnId")!.Value;
            if (Sends.AddOrUpdate(txnId, 1, (_, count) => count + 1) > 1)
            {
                return Result("<SystemException ExNum=\"CTWS807\" ExMsg=\"Request rejected - already submitted\"/>");
            }

            var receipt = Interlocked.Increment(ref NextReceipt.Value);
            var rows = regBirths.Descendants(CtsBirthRequestBuilder.Namespace + "Birth")
                .Select(b => (int.Parse(b.Attribute("RowNum")!.Value, System.Globalization.CultureInfo.InvariantCulture), b.Attribute("Etg")!.Value))
                .ToList();
            submissions[receipt] = (txnId, rows);
            return Result($"<MsgReceipt xmlns=\"http://defra.bcms.ctws/asynchronous_receipt\"><Receipt Num=\"{receipt}\"/></MsgReceipt>");
        }

        private static HttpResponseMessage Result(string inner)
        {
            var data = Convert.ToBase64String(Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>" + inner));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    $"<?xml version=\"1.0\" encoding=\"utf-8\"?><soap:Envelope xmlns:soap=\"http://schemas.xmlsoap.org/soap/envelope/\"><soap:Body><TransferDataHexResponse xmlns=\"http://www.defra.gov.uk\"><TransferDataHexResult>{data}</TransferDataHexResult></TransferDataHexResponse></soap:Body></soap:Envelope>",
                    Encoding.UTF8,
                    "text/xml"),
            };
        }

#pragma warning disable CA5351, S4790
        private static string Md5(string value) => Convert.ToHexStringLower(MD5.HashData(Encoding.ASCII.GetBytes(value)));
#pragma warning restore CA5351, S4790

        private HttpResponseMessage BirthResults(long receipt)
        {
            if (!submissions.TryGetValue(receipt, out var submission))
            {
                return Result($"<SystemException ExNum=\"CTWS002\" ExMsg=\"Receipt '{receipt}' not found\"/>");
            }

            var poll = ResultPolls.AddOrUpdate(receipt, 1, (_, count) => count + 1);
            if (poll == 1)
            {
                return Result("<SystemException ExNum=\"CTWS806\" ExMsg=\"Results not yet available\"/>");
            }

            var released = submission.Rows.Take((int)Math.Min(int.MaxValue, (long)RowsReleasedPerPoll * (poll - 1))).ToList();
            var accepted = string.Concat(released.Where(r => !RejectedEarTags.Contains(r.EarTag)).Select(r => $"<Accept RowNum=\"{r.RowNum}\"/>"));
            var rejected = string.Concat(released.Where(r => RejectedEarTags.Contains(r.EarTag)).Select(r =>
                $"<Reject><Birth RowNum=\"{r.RowNum}\" Etg=\"{r.EarTag}\"/><Causes><Cause Code=\"CTWS014\" Desc=\"Invalid Breed\" Sev=\"e\" Field=\"Brd\"/></Causes></Reject>"));
            return Result(
                $"<BirthResults xmlns=\"http://defra.bcms.ctws/register_births_request_results\"><Results TxnId=\"{submission.TxnId}\">"
                + (accepted.Length > 0 ? $"<Accepted>{accepted}</Accepted>" : string.Empty)
                + (rejected.Length > 0 ? $"<Rejected>{rejected}</Rejected>" : string.Empty)
                + "</Results></BirthResults>");
        }
    }
}
