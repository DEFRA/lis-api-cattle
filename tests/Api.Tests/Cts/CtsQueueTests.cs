// <copyright file="CtsQueueTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Cts;

using AWS.Messaging.Publishers.SQS;
using Defra.Livestock.Integrations.Cts;
using Defra.Livestock.Messaging.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

public class CtsQueueTests
{
    private readonly Mock<ISQSPublisher> publisher = new();

    [Theory]
    [InlineData(60, 60)]
    [InlineData(-5, 0)]
    [InlineData(3600, 900)]
    public async Task FetchResultsLaterAsync_DelaysTheMessageByTheSetDelay_WithinWhatSqsAllows(int setting, int expected)
    {
        var queue = new CtsQueue(publisher.Object, Options.Create(new CtsQueueOptions { QueueUrl = "q", ResultsPollDelaySeconds = setting }));
        var message = new FetchCtsResults { RequestId = Guid.NewGuid(), SubmissionId = Guid.NewGuid() };

        await queue.FetchResultsLaterAsync(message, TestContext.Current.CancellationToken);

        publisher.Verify(p => p.SendAsync(message, It.Is<SQSOptions>(o => o.DelaySeconds == expected), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void IsConfigured_OnlyWithAQueueUrl()
    {
        Assert.False(new CtsQueue(publisher.Object, Options.Create(new CtsQueueOptions())).IsConfigured);
        Assert.True(new CtsQueue(publisher.Object, Options.Create(new CtsQueueOptions { QueueUrl = "q" })).IsConfigured);
    }

    [Fact]
    public async Task TheSubscriber_QueuesEachEventAsTheMatchingKindOfCtsRequest()
    {
        var queue = new Mock<ICtsQueue>();
        queue.Setup(q => q.IsConfigured).Returns(true);
        var sent = new List<SubmitToCts>();
        queue.Setup(q => q.SubmitAsync(It.IsAny<SubmitToCts>(), It.IsAny<CancellationToken>()))
            .Callback<SubmitToCts, CancellationToken>((m, _) => sent.Add(m))
            .Returns(Task.CompletedTask);
        var subscriber = new CtsCattleEventSubscriber(queue.Object, NullLogger<CtsCattleEventSubscriber>.Instance);
        var births = CtsRequestBuilderTests.BirthsOf(1);
        var moves = CtsRequestBuilderTests.MovesOf(MovesRecorded.Off, 1);
        var deaths = new DeathsRecorded { SubmissionId = Guid.NewGuid(), Cph = "10/081/1234", RecordedAt = DateTimeOffset.UtcNow, Deaths = [new RecordedDeath("UK123456100001", new DateOnly(2026, 11, 1))] };

        await subscriber.OnBirthsRecordedAsync(births, TestContext.Current.CancellationToken);
        await subscriber.OnMovesRecordedAsync(moves, TestContext.Current.CancellationToken);
        await subscriber.OnDeathsRecordedAsync(deaths, TestContext.Current.CancellationToken);

        Assert.Equal([CtsRequestKinds.Births, CtsRequestKinds.Moves, CtsRequestKinds.Deaths], sent.Select(m => m.Kind));
        Assert.Equal([births.SubmissionId, moves.SubmissionId, deaths.SubmissionId], sent.Select(m => m.SubmissionId));
        Assert.Same(births, sent[0].Births);
        Assert.Same(moves, sent[1].Moves);
        Assert.Same(deaths, sent[2].Deaths);
    }

    [Fact]
    public async Task TheSubscriber_WhenTheQueueIsNotConfigured_QueuesNothing()
    {
        var queue = new Mock<ICtsQueue>();
        var subscriber = new CtsCattleEventSubscriber(queue.Object, NullLogger<CtsCattleEventSubscriber>.Instance);

        await subscriber.OnBirthsRecordedAsync(CtsRequestBuilderTests.BirthsOf(1), TestContext.Current.CancellationToken);

        queue.Verify(q => q.SubmitAsync(It.IsAny<SubmitToCts>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
