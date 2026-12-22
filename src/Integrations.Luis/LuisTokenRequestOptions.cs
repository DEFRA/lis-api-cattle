// <copyright file="LuisTokenRequestOptions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

/// <summary>
/// The credentials sent to LUIS's <c>RequestToken</c> (section <c>LuisApi:TokenRequest</c>), as its JSON body
/// <c>{"UserId": …, "Password": …, "CallerId": …}</c>. They are CDP secrets.
/// </summary>
public sealed class LuisTokenRequestOptions
{
    /// <summary>Gets or sets the LUIS user ID.</summary>
    public string UserId { get; set; } = string.Empty;

    /// <summary>Gets or sets the LUIS user's password.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Gets or sets the caller ID LUIS issued to LIS.</summary>
    public string CallerId { get; set; } = string.Empty;

    /// <summary>Gets the names of the settings that are not set, for the validation message.</summary>
    /// <returns>The missing setting names, such as <c>LuisApi:TokenRequest:UserId</c>.</returns>
    public IReadOnlyList<string> Missing()
    {
        var prefix = $"{LuisApiOptions.SectionName}:TokenRequest:";
        var missing = new List<string>();

        if (string.IsNullOrWhiteSpace(UserId))
        {
            missing.Add(prefix + nameof(UserId));
        }

        if (string.IsNullOrWhiteSpace(Password))
        {
            missing.Add(prefix + nameof(Password));
        }

        if (string.IsNullOrWhiteSpace(CallerId))
        {
            missing.Add(prefix + nameof(CallerId));
        }

        return missing;
    }
}
