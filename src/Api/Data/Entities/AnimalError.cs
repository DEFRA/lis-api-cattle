// <copyright file="AnimalError.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// An error recorded against an animal record, with the same CTWS code and text the API's submission validation
/// uses (LREG-1003).
/// </summary>
public class AnimalError
{
    public AnimalError(string errorCode, string errorText, string source, DateTimeOffset createdAt, string? invalidValue = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(errorText);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);

        ErrorCode = errorCode;
        ErrorText = errorText;
        Source = source;
        CreatedAt = createdAt;
        InvalidValue = string.IsNullOrWhiteSpace(invalidValue) ? null : invalidValue;
    }

    public long Id { get; }

    /// <summary>Gets the animal's ID, set by EF Core from the animal the error was added to.</summary>
    public long AnimalId { get; }

    public string ErrorCode { get; private set; }

    public string ErrorText { get; private set; }

    /// <summary>Gets where the error came from (see <see cref="ErrorSources"/>).</summary>
    public string Source { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Gets the value that broke the rule, when there is one (a breed code that matched no breed, say).</summary>
    public string? InvalidValue { get; private set; }
}
