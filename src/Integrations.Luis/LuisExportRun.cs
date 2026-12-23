// <copyright file="LuisExportRun.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

/// <summary>What one download of the LUIS export took.</summary>
/// <param name="Pages">The pages downloaded.</param>
/// <param name="Tags">The tag records queued.</param>
/// <param name="StoppedAtPageLimit">Whether the download stopped at the page limit with more still to come.</param>
public sealed record LuisExportRun(int Pages, int Tags, bool StoppedAtPageLimit);
