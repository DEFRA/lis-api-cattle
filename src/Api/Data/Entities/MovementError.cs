// <copyright file="MovementError.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// A rule a journey broke (LREG-1061). The journey is still recorded: an error blocks some later actions, but never
/// stops the movement existing.
/// </summary>
public class MovementError
{
    public MovementError(string errorCode, string errorText, string source, DateTimeOffset createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(errorText);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);

        ErrorCode = errorCode;
        ErrorText = errorText;
        Source = source;
        CreatedAt = createdAt;
    }

    public long Id { get; }

    /// <summary>Gets the movement's ID, set by EF Core from the movement the error was added to.</summary>
    public long MovementId { get; }

    public string ErrorCode { get; private set; }

    public string ErrorText { get; private set; }

    /// <summary>Gets where the error came from (see <see cref="ErrorSources"/>).</summary>
    public string Source { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
