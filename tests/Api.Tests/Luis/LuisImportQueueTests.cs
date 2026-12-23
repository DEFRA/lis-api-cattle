// <copyright file="LuisImportQueueTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Luis;

using AWS.Messaging.Publishers.SQS;
using Defra.Livestock.Integrations.Luis;
using Microsoft.Extensions.Options;
using Moq;

public class LuisImportQueueTests
{
    [Fact]
    public async Task SendAsync_SendsEveryMessageInOneGroup_DeduplicatedByItsContent()
    {
        var publisher = new Mock<ISQSPublisher>();
        var queue = new LuisImportQueue(publisher.Object, Options.Create(new LuisQueueOptions { QueueUrl = "q.fifo" }));
        var message = LuisSamples.Message(LuisSamples.Record("UK240001304599", 1));

        await queue.SendAsync(message, TestContext.Current.CancellationToken);

        publisher.Verify(
            p => p.SendAsync(
                message,
                It.Is<SQSOptions>(o => o.MessageGroupId == LuisImportQueue.MessageGroupId && o.MessageDeduplicationId == LuisImportQueue.DeduplicationIdOf(message)),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public void DeduplicationIdOf_IsTheSameForTheSameContentAndDiffersOtherwise()
    {
        var first = LuisSamples.Message(LuisSamples.Record("UK240001304599", 1));
        var same = LuisSamples.Message(LuisSamples.Record("UK240001304599", 1));
        var other = LuisSamples.Message(LuisSamples.Record("UK240001304599", 2));

        LuisImportQueue.DeduplicationIdOf(same).ShouldBe(LuisImportQueue.DeduplicationIdOf(first));
        LuisImportQueue.DeduplicationIdOf(other).ShouldNotBe(LuisImportQueue.DeduplicationIdOf(first));
        LuisImportQueue.DeduplicationIdOf(first).Length.ShouldBeInRange(1, 128);
    }

    [Fact]
    public void IsConfigured_OnlyWithAQueueUrl()
    {
        var publisher = Mock.Of<ISQSPublisher>();
        new LuisImportQueue(publisher, Options.Create(new LuisQueueOptions())).IsConfigured.ShouldBeFalse();
        new LuisImportQueue(publisher, Options.Create(new LuisQueueOptions { QueueUrl = "q.fifo" })).IsConfigured.ShouldBeTrue();
    }
}
