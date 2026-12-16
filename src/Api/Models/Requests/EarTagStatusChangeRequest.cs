// <copyright file="EarTagStatusChangeRequest.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Models.Requests;

/// <summary>
/// The body of a request to change an ear tag's status: use, cancel, reinstate, death or resurrect.
/// </summary>
public sealed class EarTagStatusChangeRequest
{
    /// <summary>Gets or sets who is making the change; recorded in the tag's history.</summary>
    public string ChangedBy { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets why the change is being made. Required to cancel a tag, ignored when marking a tag used and
    /// optional otherwise.
    /// </summary>
    public string? Reason { get; set; }
}
