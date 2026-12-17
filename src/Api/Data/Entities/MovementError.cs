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
    public MovementError(Guid movementId, string errorCode, string errorText, string source, DateTimeOffset createdAt)
    {
        if (movementId == Guid.Empty)
        {
            throw new ArgumentException("Movement ID must be valid.", nameof(movementId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(errorText);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);

        Id = Guid.NewGuid();
        MovementId = movementId;
        ErrorCode = errorCode;
        ErrorText = errorText;
        Source = source;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public Guid MovementId { get; private set; }

    public string ErrorCode { get; private set; }

    public string ErrorText { get; private set; }

    /// <summary>Gets where the error came from (see <see cref="ErrorSources"/>).</summary>
    public string Source { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
