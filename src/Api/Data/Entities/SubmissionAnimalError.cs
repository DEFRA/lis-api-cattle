// <copyright file="SubmissionAnimalError.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

public class SubmissionAnimalError
{
    public SubmissionAnimalError(SubmissionAnimal animal, string errorCode, string errorText)
    {
        ArgumentNullException.ThrowIfNull(animal);
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(errorText);

        Animal = animal;
        AnimalId = animal.Id;
        ErrorCode = errorCode;
        ErrorText = errorText;
        CreatedAt = DateTime.UtcNow;
    }

    // For EF Core materialisation.
    private SubmissionAnimalError()
    {
    }

    public long Id { get; }

    public long AnimalId { get; }

    public SubmissionAnimal Animal { get; private set; } = null!;

    public string ErrorCode { get; private set; } = string.Empty;

    public string ErrorText { get; private set; } = string.Empty;

    public DateTime? CreatedAt { get; private set; }
}
