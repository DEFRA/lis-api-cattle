// <copyright file="Animal.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// The LIS master record for one animal, keyed by its ear tag (LREG-1003). It is created in the
/// <see cref="AnimalStatuses.Pending"/> state when the registration bundle that names the animal is received, and it
/// keeps a link to the submission and submission animal that created it. Errors CTS reports for the animal are
/// recorded against it.
/// </summary>
public class Animal
{
    /// <summary>The error source for errors CTS reported.</summary>
    public const string CtsErrorSource = "cts";

    private readonly List<AnimalError> errors = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="Animal"/> class, in the <see cref="AnimalStatuses.Pending"/>
    /// state, with the details received for the submission animal.
    /// </summary>
    /// <param name="submissionAnimal">The submission animal that names this animal.</param>
    /// <param name="earTag">The animal's normalised ear tag, which identifies it across every submission.</param>
    public Animal(SubmissionAnimal submissionAnimal, string earTag)
    {
        ArgumentNullException.ThrowIfNull(submissionAnimal);
        ArgumentException.ThrowIfNullOrWhiteSpace(earTag);

        Id = Guid.NewGuid();
        EarTag = earTag;
        Status = AnimalStatuses.Pending;
        DateBirth = submissionAnimal.DateBirth;
        Sex = submissionAnimal.Sex;
        Breed = submissionAnimal.Breed;
        DamType = submissionAnimal.DamType;
        DamGeneticEarTag = submissionAnimal.DamGeneticEarTag;
        DamSurrogateEarTag = submissionAnimal.DamSurrogateEarTag;
        SireEarTag = submissionAnimal.SireEarTag;
        SireName = submissionAnimal.SireName;
        SubmissionId = submissionAnimal.SubmissionId;
        SubmissionAnimalId = submissionAnimal.Id;
        CreatedAt = DateTimeOffset.UtcNow;
    }

    private Animal()
    {
    }

    public Guid Id { get; private set; }

    public string EarTag { get; private set; } = string.Empty;

    public string Status { get; private set; } = string.Empty;

    public DateOnly? DateBirth { get; private set; }

    public string? Sex { get; private set; }

    public string? Breed { get; private set; }

    public string? DamType { get; private set; }

    public string? DamGeneticEarTag { get; private set; }

    public string? DamSurrogateEarTag { get; private set; }

    public string? SireEarTag { get; private set; }

    public string? SireName { get; private set; }

    /// <summary>Gets the submission that created this record.</summary>
    public Guid SubmissionId { get; private set; }

    /// <summary>Gets the submission animal that created this record.</summary>
    public Guid SubmissionAnimalId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    /// <summary>
    /// Gets the holding the animal is on now, or <see langword="null"/> while it is between holdings or dead
    /// (LREG-1061). It is a cached copy of the animal's movements, changed only with them.
    /// </summary>
    public string? CurrentCph { get; private set; }

    /// <summary>Gets the date the animal arrived on, or left, its <see cref="CurrentCph"/>.</summary>
    public DateOnly? CurrentCphSince { get; private set; }

    /// <summary>Gets the date the animal died, once it is <see cref="AnimalStatuses.Dead"/>.</summary>
    public DateOnly? DateOfDeath { get; private set; }

    /// <summary>Gets a value indicating whether the animal is dead, so cannot take part in a move.</summary>
    public bool IsDead => Status == AnimalStatuses.Dead;

    public IReadOnlyCollection<AnimalError> Errors => errors.AsReadOnly();

    /// <summary>
    /// Records that the animal is now on a holding: its birth holding, or the holding a move took it on to.
    /// </summary>
    /// <param name="cph">The holding.</param>
    /// <param name="since">The date it arrived.</param>
    /// <param name="at">When the change was recorded.</param>
    public void PlaceOnHolding(string cph, DateOnly since, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cph);
        ThrowIfDead("placed on a holding");

        CurrentCph = cph;
        CurrentCphSince = since;
        UpdatedAt = at;
    }

    /// <summary>
    /// Records that the animal left its holding and has not yet been reported on to another one.
    /// </summary>
    /// <param name="date">The date it left.</param>
    /// <param name="at">When the change was recorded.</param>
    public void TakeOffHolding(DateOnly date, DateTimeOffset at)
    {
        ThrowIfDead("taken off a holding");

        CurrentCph = null;
        CurrentCphSince = date;
        UpdatedAt = at;
    }

    /// <summary>
    /// Records that the animal has died: it is no longer on any holding, and cannot be moved again. The caller
    /// changes the ear tag to dead in the same save, because the animal's status drives it.
    /// </summary>
    /// <param name="dateOfDeath">The date it died (for a death move, the date it went off the holding).</param>
    /// <param name="at">When the death was recorded.</param>
    public void RecordDeath(DateOnly dateOfDeath, DateTimeOffset at)
    {
        ThrowIfDead("recorded as dead");

        Status = AnimalStatuses.Dead;
        DateOfDeath = dateOfDeath;
        CurrentCph = null;
        CurrentCphSince = dateOfDeath;
        UpdatedAt = at;
    }

    /// <summary>
    /// Records that CTS accepted the animal: a pending animal becomes <see cref="AnimalStatuses.Registered"/>.
    /// An animal that already has its outcome is left as it is.
    /// </summary>
    /// <param name="at">When the outcome was recorded.</param>
    /// <returns><see langword="true"/> if the animal changed.</returns>
    public bool RecordCtsAccepted(DateTimeOffset at)
    {
        if (Status != AnimalStatuses.Pending)
        {
            return false;
        }

        Status = AnimalStatuses.Registered;
        UpdatedAt = at;
        return true;
    }

    /// <summary>
    /// Records that CTS rejected the animal: a pending animal moves to <see cref="AnimalStatuses.Error"/>, and each
    /// error is stored once per code, so recording the same CTS response again adds no rows.
    /// </summary>
    /// <param name="causes">The errors, as CTWS code and text.</param>
    /// <param name="at">When the errors were recorded.</param>
    /// <returns><see langword="true"/> if the animal changed.</returns>
    public bool RecordCtsRejected(IEnumerable<(string ErrorCode, string ErrorText)> causes, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(causes);

        var changed = false;
        if (Status == AnimalStatuses.Pending)
        {
            Status = AnimalStatuses.Error;
            changed = true;
        }

        foreach (var (errorCode, errorText) in causes)
        {
            if (string.IsNullOrWhiteSpace(errorCode)
                || errors.Exists(e => string.Equals(e.ErrorCode, errorCode, StringComparison.Ordinal)))
            {
                continue;
            }

            errors.Add(new AnimalError(Id, errorCode, string.IsNullOrWhiteSpace(errorText) ? errorCode : errorText, CtsErrorSource, at));
            changed = true;
        }

        if (changed)
        {
            UpdatedAt = at;
        }

        return changed;
    }

    private void ThrowIfDead(string action)
    {
        if (IsDead)
        {
            throw new InvalidOperationException($"Animal {EarTag} is dead, so it cannot be {action}.");
        }
    }
}
