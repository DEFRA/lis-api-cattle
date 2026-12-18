// <copyright file="CattleErrorResponse.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Models.Responses;

using System.ComponentModel;

/// <summary>
/// Represents an error response for cattle.
/// </summary>
public class CattleErrorResponse
{
    /// <summary>
    /// Gets or sets the error code.
    /// </summary>
    [Description("The error code.")]
    public string ErrorCode { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the error text.
    /// </summary>
    [Description("The error text.")]
    public string ErrorText { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the value that broke the rule, when there is one (a breed code that matched no breed, say).
    /// </summary>
    [Description("The value that broke the rule, when there is one.")]
    public string? InvalidValue { get; set; }
}
