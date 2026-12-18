// <copyright file="EarTagSummaryResponse.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Models.Responses;

/// <summary>
/// An ear tag in a holding's list of tags: its number and current status. The full details of one tag are returned by
/// <see cref="EarTagResponse"/>.
/// </summary>
public sealed class EarTagSummaryResponse
{
    /// <summary>Gets the ear tag number, without spaces (for example <c>UK123456700001</c>).</summary>
    public required string Tag { get; init; }

    /// <summary>Gets the status code: NEW, CANCELLED, USED or DEAD.</summary>
    public required string Status { get; init; }
}
