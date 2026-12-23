// <copyright file="ImportLuisTagsHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

using System.Diagnostics.CodeAnalysis;
using Defra.Livestock.Messaging;
using Microsoft.Extensions.Logging;

/// <summary>
/// Imports each <see cref="ImportLuisTags"/> on the LUIS import queue.
/// </summary>
public sealed partial class ImportLuisTagsHandler(
    ILuisTagImporter importer,
    ILogger<ImportLuisTagsHandler> logger)
    : MessageHandler<ImportLuisTags>(logger)
{
    /// <inheritdoc />
    protected override async Task HandleAsync(ImportLuisTags message, CancellationToken cancellationToken)
    {
        var summary = await importer.ImportAsync(message, cancellationToken);
        LogImported(
            string.Join(",", message.ExportIds),
            message.Part,
            message.Parts,
            message.Tags.Count,
            summary.TagsAdded,
            summary.PiecesAdded,
            summary.Cancelled,
            summary.Replicas,
            summary.Unchanged,
            summary.Rejected);
    }

    [SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters", Justification = "This is a logging method.")]
    [LoggerMessage(LogLevel.Information, "LUIS export {ExportIds} part {Part} of {Parts} imported: {Records} records; {TagsAdded} tags added, {PiecesAdded} pieces added, {Cancelled} cancelled, {Replicas} replicas, {Unchanged} unchanged, {Rejected} rejected")]
    private partial void LogImported(
        string exportIds,
        int part,
        int parts,
        int records,
        int tagsAdded,
        int piecesAdded,
        int cancelled,
        int replicas,
        int unchanged,
        int rejected);
}
