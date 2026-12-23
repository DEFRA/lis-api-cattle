// <copyright file="LuisExportPoller.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Downloads the LUIS export: one page after another while LUIS says there is more, queueing each page before
/// asking for the next. Downloading a page consumes it, so a page that cannot be queued is logged with its export IDs,
/// for LUIS to reissue, and the download stops.
/// </summary>
public sealed partial class LuisExportPoller(
    ILuisClient client,
    ILuisImportQueue queue,
    IOptions<LuisApiOptions> apiOptions,
    IOptions<LuisQueueOptions> queueOptions,
    ILogger<LuisExportPoller> logger)
{
    /// <summary>Downloads and queues the export.</summary>
    /// <param name="cancellationToken">Cancelled when the service stops; checked only between pages.</param>
    /// <returns>What the download took.</returns>
    /// <exception cref="LuisRequestException">LUIS could not be called; the pages before were queued.</exception>
    public async Task<LuisExportRun> RunAsync(CancellationToken cancellationToken)
    {
        var maxPages = Math.Max(1, apiOptions.Value.MaxPagesPerRun);
        var pages = 0;
        var tags = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var page = await client.ExportAsync(cancellationToken);
            pages++;

            var records = page.Tags ?? [];
            var exportIds = LuisExportMapper.ExportIdsOf(page);
            LogPageDownloaded(pages, records.Count, page.Further, string.Join(",", exportIds));

            if (records.Count != page.Records)
            {
                LogRecordCountDiffers(pages, records.Count, page.Records);
            }

            await QueueAsync(LuisExportMapper.ToMessages(page, queueOptions.Value.MaxTagsPerMessage), records.Count, exportIds);
            tags += records.Count;

            if (!page.Further)
            {
                return new LuisExportRun(pages, tags, StoppedAtPageLimit: false);
            }

            if (records.Count == 0)
            {
                // More to come but nothing sent: stop rather than ask again at once; the next download carries on.
                LogEmptyPageWithMoreToCome(pages);
                return new LuisExportRun(pages, tags, StoppedAtPageLimit: false);
            }

            if (pages >= maxPages)
            {
                LogStoppedAtPageLimit(maxPages);
                return new LuisExportRun(pages, tags, StoppedAtPageLimit: true);
            }
        }
    }

    private async Task QueueAsync(IReadOnlyList<ImportLuisTags> messages, int records, IReadOnlyList<int> exportIds)
    {
        foreach (var message in messages)
        {
            try
            {
                // Not cancelled on shutdown: the page is already consumed, so it is queued or it is lost.
                await queue.SendAsync(message, CancellationToken.None);
            }
            catch (Exception ex)
            {
                LogPageNotQueued(string.Join(",", exportIds), records, message.Part, message.Parts, ex);
                throw;
            }
        }
    }

    [LoggerMessage(LogLevel.Information, "LUIS export page {Page} downloaded: {Records} records, more to come: {Further}, export IDs {ExportIds}")]
    private partial void LogPageDownloaded(int page, int records, bool further, string exportIds);

    [LoggerMessage(LogLevel.Warning, "LUIS export page {Page} holds {Records} records but says it holds {Stated}")]
    private partial void LogRecordCountDiffers(int page, int records, int stated);

    [LoggerMessage(LogLevel.Warning, "LUIS export page {Page} was empty but said there is more to come; the download stops until the next run")]
    private partial void LogEmptyPageWithMoreToCome(int page);

    [LoggerMessage(LogLevel.Warning, "The LUIS export download stopped at its limit of {MaxPages} pages with more to come; the next run carries on")]
    private partial void LogStoppedAtPageLimit(int maxPages);

    [LoggerMessage(LogLevel.Critical, "A downloaded LUIS export page could not be queued (part {Part} of {Parts}, {Records} records) and is lost: ask LUIS to reissue export IDs {ExportIds}")]
    private partial void LogPageNotQueued(string exportIds, int records, int part, int parts, Exception exception);
}
