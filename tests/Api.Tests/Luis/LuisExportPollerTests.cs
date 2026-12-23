// <copyright file="LuisExportPollerTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Luis;

using Defra.Livestock.Integrations.Luis;
using Defra.Livestock.Integrations.Luis.Export;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

public class LuisExportPollerTests
{
    private readonly Mock<ILuisClient> client = new();
    private readonly Mock<ILuisImportQueue> queue = new();
    private readonly List<ImportLuisTags> queued = [];
    private readonly List<string> calls = [];

    public LuisExportPollerTests()
    {
        queue.Setup(q => q.SendAsync(It.IsAny<ImportLuisTags>(), It.IsAny<CancellationToken>()))
            .Callback<ImportLuisTags, CancellationToken>((m, _) =>
            {
                queued.Add(m);
                calls.Add($"queue {m.ExportIds[0]}");
            })
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task RunAsync_DownloadsWhileThereIsMore_QueueingEachPageBeforeAskingForTheNext()
    {
        Pages(PageOf(1, 2, further: true), PageOf(2, 2, further: true), PageOf(3, 1, further: false));

        var run = await Poller().RunAsync(TestContext.Current.CancellationToken);

        run.ShouldBe(new LuisExportRun(3, 5, StoppedAtPageLimit: false));
        calls.ShouldBe(["export", "queue 1", "export", "queue 2", "export", "queue 3"]);
    }

    [Fact]
    public async Task RunAsync_WhenNothingIsExported_QueuesNothing()
    {
        Pages(new LuisExportResponse { Tags = [], Further = false });

        var run = await Poller().RunAsync(TestContext.Current.CancellationToken);

        run.ShouldBe(new LuisExportRun(1, 0, StoppedAtPageLimit: false));
        queued.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_StopsAtThePageLimit()
    {
        Pages(PageOf(1, 1, true), PageOf(2, 1, true), PageOf(3, 1, true));

        var run = await Poller(maxPages: 2).RunAsync(TestContext.Current.CancellationToken);

        run.ShouldBe(new LuisExportRun(2, 2, StoppedAtPageLimit: true));
        client.Verify(c => c.ExportAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task RunAsync_WhenAnEmptyPageSaysThereIsMore_Stops()
    {
        Pages(new LuisExportResponse { Tags = [], Further = true }, PageOf(2, 1, false));

        var run = await Poller().RunAsync(TestContext.Current.CancellationToken);

        run.Pages.ShouldBe(1);
        client.Verify(c => c.ExportAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RunAsync_SplitsAPageIntoMessagesOfTheSetSize()
    {
        Pages(PageOf(1, 5, false));

        await Poller(maxTagsPerMessage: 2).RunAsync(TestContext.Current.CancellationToken);

        queued.Select(m => m.Tags.Count).ShouldBe([2, 2, 1]);
    }

    [Fact]
    public async Task RunAsync_WhenAPageCannotBeQueued_StopsWithoutDownloadingMore()
    {
        Pages(PageOf(1, 1, true), PageOf(2, 1, false));
        queue.Setup(q => q.SendAsync(It.IsAny<ImportLuisTags>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SQS is down"));

        await Should.ThrowAsync<InvalidOperationException>(() => Poller().RunAsync(TestContext.Current.CancellationToken));

        client.Verify(c => c.ExportAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RunAsync_QueuesADownloadedPageEvenWhenStopping()
    {
        using var stopping = new CancellationTokenSource();
        client.Setup(c => c.ExportAsync(It.IsAny<CancellationToken>()))
            .Callback(stopping.Cancel)
            .ReturnsAsync(PageOf(1, 1, true));

        await Should.ThrowAsync<OperationCanceledException>(() => Poller().RunAsync(stopping.Token));

        queue.Verify(q => q.SendAsync(It.IsAny<ImportLuisTags>(), CancellationToken.None), Times.Once);
        client.Verify(c => c.ExportAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RunAsync_WhenLuisFails_Throws()
    {
        client.Setup(c => c.ExportAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new LuisRequestException("down"));

        await Should.ThrowAsync<LuisRequestException>(() => Poller().RunAsync(TestContext.Current.CancellationToken));

        queued.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_WhenAPageSaysItHoldsMoreThanItDoes_QueuesWhatItHolds()
    {
        // As the sandbox answered: 2000 records on the page, "Records": 6000.
        Pages(PageOf(1, 2, further: false) with { Records = 6 });

        var run = await Poller().RunAsync(TestContext.Current.CancellationToken);

        run.ShouldBe(new LuisExportRun(1, 2, StoppedAtPageLimit: false));
        queued.ShouldHaveSingleItem().Tags.Count.ShouldBe(2);
    }

    [Fact]
    public async Task RunAsync_WhenAPageHasNoTags_TreatsItAsEmpty()
    {
        Pages(new LuisExportResponse { Tags = null, Records = 0, Further = false });

        var run = await Poller().RunAsync(TestContext.Current.CancellationToken);

        run.ShouldBe(new LuisExportRun(1, 0, StoppedAtPageLimit: false));
        queued.ShouldBeEmpty();
    }

    private static LuisExportResponse PageOf(int exportId, int records, bool further) => new()
    {
        Tags = Enumerable.Range(1, records)
            .Select(i => new LuisExportRecord { ExportId = exportId, Status = "New", ForTag = 1, Tag = new LuisTag { PrintedTag = $"UK24000130{exportId:D2}{i:D2}" } })
            .ToList(),
        Records = records,
        Further = further,
    };

    private void Pages(params LuisExportResponse[] pages)
    {
        var next = new Queue<LuisExportResponse>(pages);
        client.Setup(c => c.ExportAsync(It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("export"))
            .ReturnsAsync(next.Dequeue);
    }

    private LuisExportPoller Poller(int maxPages = 500, int maxTagsPerMessage = 200) => new(
        client.Object,
        queue.Object,
        Options.Create(new LuisApiOptions { MaxPagesPerRun = maxPages }),
        Options.Create(new LuisQueueOptions { MaxTagsPerMessage = maxTagsPerMessage }),
        NullLogger<LuisExportPoller>.Instance);
}
