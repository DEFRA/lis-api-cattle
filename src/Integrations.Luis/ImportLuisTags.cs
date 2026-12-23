// <copyright file="ImportLuisTags.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

/// <summary>
/// A message on the LUIS import FIFO queue: some or all of one downloaded export page, for the importer. The messages
/// are handled one at a time, in the order the pages were downloaded.
/// </summary>
public sealed record ImportLuisTags
{
    /// <summary>The message type identifier on the bus.</summary>
    public const string MessageType = "defra.livestock.cattle.luis.import-tags.v1";

    /// <summary>Gets the LUIS export IDs of the page, to quote when asking LUIS to reissue it.</summary>
    public required IReadOnlyList<int> ExportIds { get; init; }

    /// <summary>Gets which part of the page this is, from 1, when a page was split to fit SQS.</summary>
    public required int Part { get; init; }

    /// <summary>Gets how many parts the page was split into.</summary>
    public required int Parts { get; init; }

    /// <summary>Gets the tag records, in the order LUIS sent them.</summary>
    public required IReadOnlyList<LuisTagRecord> Tags { get; init; }
}
