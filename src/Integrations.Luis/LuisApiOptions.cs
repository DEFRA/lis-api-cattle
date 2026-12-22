// <copyright file="LuisApiOptions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

using System.ComponentModel.DataAnnotations;

/// <summary>
/// The LUIS identification API (section <c>LuisApi</c>) and how often its ear tag export is downloaded. The token
/// request's credentials are CDP secrets.
/// </summary>
public sealed class LuisApiOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "LuisApi";

    /// <summary>Gets or sets the API's base URL, ending in <c>/</c>. Empty: the export is not downloaded.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the API version in the paths (<c>Api/{v}/RequestToken</c>, <c>Hsa/{v}/Export</c>).</summary>
    [Required]
    public string ApiVersion { get; set; } = "1.0";

    /// <summary>Gets or sets the credentials sent to <c>RequestToken</c>; all three are required once <see cref="BaseUrl"/> is set.</summary>
    public LuisTokenRequestOptions TokenRequest { get; set; } = new();

    /// <summary>Gets or sets the timeout for one LUIS call, in milliseconds.</summary>
    [Range(1, int.MaxValue)]
    public int TimeoutMilliseconds { get; set; } = 60_000;

    /// <summary>Gets or sets a value indicating whether this instance downloads the export.</summary>
    public bool EnablePoller { get; set; } = true;

    /// <summary>Gets or sets how long to wait between downloads, in minutes.</summary>
    [Range(1, 24 * 60)]
    public int PollIntervalMinutes { get; set; } = 15;

    /// <summary>
    /// Gets or sets the most pages one download takes. It stops a download that LUIS keeps saying has more to come;
    /// the rest is taken by the next download.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int MaxPagesPerRun { get; set; } = 500;

    /// <summary>Gets a value indicating whether the API is configured.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(BaseUrl);
}
