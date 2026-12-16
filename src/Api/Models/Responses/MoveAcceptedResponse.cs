// <copyright file="MoveAcceptedResponse.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Models.Responses;

using System.ComponentModel;

/// <summary>
/// The acknowledgement returned once a move bundle has been queued for processing.
/// </summary>
public class MoveAcceptedResponse
{
    /// <summary>The status of a bundle that has been queued but not yet processed.</summary>
    public const string AcceptedStatus = "accepted";

    /// <summary>
    /// Gets or sets the bundle (submission) ID to use for later lookups.
    /// </summary>
    [Description("The bundle (submission) ID to use for later lookups.")]
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the client reference supplied with the bundle.
    /// </summary>
    [Description("The client reference supplied with the bundle.")]
    public string ClientReference { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the bundle status, which is always 'accepted' in this response.
    /// </summary>
    [Description("The bundle status, which is always 'accepted' in this response.")]
    public string Status { get; set; } = AcceptedStatus;
}
