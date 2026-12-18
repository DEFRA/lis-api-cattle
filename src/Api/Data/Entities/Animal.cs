// <copyright file="Animal.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// The LIS master record for one animal, keyed by its ear tag (LREG-1003). It is created in the
/// <see cref="AnimalStatuses.Pending"/> state when the registration bundle that names the animal is received, and it
/// keeps a link to the submission and submission animal that created it. What CTS says about its birth is recorded
/// in <see cref="CtsStatus"/>, with any CTS errors, and never changes its status.
/// </summary>
public class Animal
{
    /// <summary>The error source for errors CTS reported.</summary>
    public const string CtsErrorSource = ErrorSources.Cts;

    private readonly List<AnimalError> errors = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="Animal"/> class, in the <see cref="AnimalStatuses.Pending"/>
    /// state, with the details received for the submission animal.
    /// </summary>
    /// <param name="submissionAnimal">The submission animal that names this animal.</param>
    /// <param name="earTag">The animal's normalised ear tag, which identifies it across every submission.</param>
    /// <param name="breed">The breed the bundle's breed code names, or <see langword="null"/> when it names none.</param>
    /// <param name="sexId">The sex the bundle gave (see <see cref="Entities.Sex"/>); unknown when not given.</param>
    public Animal(SubmissionAnimal submissionAnimal, string earTag, Breed? breed = null, short sexId = Entities.Sex.UnknownId)
    {
        ArgumentNullException.ThrowIfNull(submissionAnimal);
        ArgumentException.ThrowIfNullOrWhiteSpace(earTag);

        EarTag = earTag;
        Status = AnimalStatuses.Pending;
        CtsStatus = CtsStatuses.Pending;
        DateBirth = submissionAnimal.DateBirth;
        Breed = breed;
        BreedId = breed?.Id;
        SexId = sexId;
        DamType = submissionAnimal.DamType;
        DamGeneticEarTag = submissionAnimal.DamGeneticEarTag;
        DamSurrogateEarTag = submissionAnimal.DamSurrogateEarTag;
        SireEarTag = submissionAnimal.SireEarTag;
        SireName = submissionAnimal.SireName;
        Submission = submissionAnimal.Submission;
        SubmissionId = submissionAnimal.SubmissionId;
        SubmissionAnimal = submissionAnimal;
        SubmissionAnimalId = submissionAnimal.Id;
        CreatedAt = DateTimeOffset.UtcNow;
    }

    private Animal()
    {
    }

    /// <summary>Gets the ID, assigned by the database when the animal is first saved.</summary>
    public long Id { get; }

    public string EarTag { get; private set; } = string.Empty;

    public string Status { get; private set; } = string.Empty;

    /// <summary>
    /// Gets what CTS has said about the animal's birth (see <see cref="CtsStatuses"/>), or <see langword="null"/> for
    /// an animal LIS did not register. It never changes <see cref="Status"/>: an animal stays pending until its
    /// passport is issued.
    /// </summary>
    public string? CtsStatus { get; private set; }

    public DateOnly? DateBirth { get; private set; }

    /// <summary>Gets the sex (see <see cref="Entities.Sex"/>).</summary>
    public short SexId { get; private set; }

    /// <summary>Gets the sex, when it is loaded.</summary>
    public Sex? Sex { get; }

    /// <summary>Gets the breed, or <see langword="null"/> when the bundle's breed code named none.</summary>
    public int? BreedId { get; private set; }

    /// <summary>Gets the breed, when it is loaded or the record is new.</summary>
    public Breed? Breed { get; private set; }

    public string? DamType { get; private set; }

    public string? DamGeneticEarTag { get; private set; }

    public string? DamSurrogateEarTag { get; private set; }

    public string? SireEarTag { get; private set; }

    public string? SireName { get; private set; }

    /// <summary>Gets the submission that created this record.</summary>
    public long SubmissionId { get; private set; }

    /// <summary>Gets the submission that created this record, when it is loaded or the record is new.</summary>
    public Submission? Submission { get; private set; }

    /// <summary>Gets the submission animal that created this record.</summary>
    public long SubmissionAnimalId { get; private set; }

    /// <summary>Gets the submission animal that created this record, when it is loaded or the record is new.</summary>
    public SubmissionAnimal? SubmissionAnimal { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    /// <summary>
    /// Gets the holding the animal is on now, or <see langword="null"/> while it is between holdings or dead
    /// (LREG-1061). It is a cached copy of the animal's movements, changed only with them.
    /// </summary>
    public string? CurrentCph { get; private set; }

    /// <summary>Gets the date the animal arrived on, or left, its <see cref="CurrentCph"/>.</summary>
    public DateOnly? CurrentCphSince { get; private set; }

    /// <summary>Gets the holding the animal was born on. It never changes, unlike <see cref="CurrentCph"/>.</summary>
    public string? BirthCph { get; private set; }

    /// <summary>Gets the date the animal died, once it is <see cref="AnimalStatuses.Dead"/>.</summary>
    public DateOnly? DateOfDeath { get; private set; }

    /// <summary>
    /// Gets where the animal died, as the submission gave it: the keeper's holding, an abattoir, a vet and so on.
    /// </summary>
    public string? DeathCph { get; private set; }

    /// <summary>Gets why the animal died, as the submission gave it.</summary>
    public string? DeathReason { get; private set; }

    /// <summary>Gets a value indicating whether the animal is dead, so cannot take part in a move.</summary>
    public bool IsDead => Status == AnimalStatuses.Dead;

    public IReadOnlyCollection<AnimalError> Errors => errors.AsReadOnly();

    /// <summary>
    /// Records the holding the animal was born on, and puts it there.
    /// </summary>
    /// <param name="cph">The birth holding.</param>
    /// <param name="dateOfBirth">The date it was born.</param>
    /// <param name="at">When the birth was recorded.</param>
    public void RecordBirth(string cph, DateOnly dateOfBirth, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cph);

        BirthCph = cph;
        PlaceOnHolding(cph, dateOfBirth, at);
    }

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
    /// <param name="dateOfDeath">The date it died.</param>
    /// <param name="at">When the death was recorded.</param>
    /// <param name="deathCph">Where it died, as the submission gave it.</param>
    /// <param name="reason">Why it died, as the submission gave it.</param>
    public void RecordDeath(DateOnly dateOfDeath, DateTimeOffset at, string? deathCph = null, string? reason = null)
    {
        ThrowIfDead("recorded as dead");

        Status = AnimalStatuses.Dead;
        DateOfDeath = dateOfDeath;
        DeathCph = string.IsNullOrWhiteSpace(deathCph) ? null : deathCph;
        DeathReason = string.IsNullOrWhiteSpace(reason) ? null : reason;
        CurrentCph = null;
        CurrentCphSince = dateOfDeath;
        UpdatedAt = at;
    }

    /// <summary>
    /// Records a rule the animal broke, found by LIS validation. The animal is still recorded: the error blocks
    /// some later actions. A rule already recorded against the animal is not recorded again.
    /// </summary>
    /// <param name="errorCode">The rule's code.</param>
    /// <param name="errorText">The rule's text.</param>
    /// <param name="at">When the error was found.</param>
    /// <param name="invalidValue">The value that broke the rule, when there is one.</param>
    /// <returns><see langword="true"/> if the error was added.</returns>
    public bool AddError(string errorCode, string errorText, DateTimeOffset at, string? invalidValue = null)
    {
        if (errors.Exists(e => string.Equals(e.ErrorCode, errorCode, StringComparison.Ordinal)))
        {
            return false;
        }

        errors.Add(new AnimalError(errorCode, errorText, ErrorSources.Api, at, invalidValue));
        return true;
    }

    /// <summary>
    /// Records what CTS said about the animal's birth (see <see cref="CtsStatuses"/>). When CTS rejected it, or
    /// failed the request, each error is stored once per code, with the CTS source. The animal's own status is not
    /// changed, and a final answer is never undone by a later <see cref="CtsStatuses.Sent"/>, so recording the same
    /// outcome again changes nothing.
    /// </summary>
    /// <param name="status">What CTS said.</param>
    /// <param name="causes">The errors, as CTWS code and text.</param>
    /// <param name="at">When the outcome was recorded.</param>
    /// <returns><see langword="true"/> if the animal changed.</returns>
    public bool RecordCtsOutcome(string status, IEnumerable<(string ErrorCode, string ErrorText)> causes, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        ArgumentNullException.ThrowIfNull(causes);

        if (CtsStatuses.IsFinal(CtsStatus) && status == CtsStatuses.Sent)
        {
            return false;
        }

        var changed = false;
        if (CtsStatus != status)
        {
            CtsStatus = status;
            changed = true;
        }

        if (status is CtsStatuses.Rejected or CtsStatuses.Failed)
        {
            foreach (var (errorCode, errorText) in causes)
            {
                if (string.IsNullOrWhiteSpace(errorCode)
                    || errors.Exists(e => string.Equals(e.ErrorCode, errorCode, StringComparison.Ordinal)))
                {
                    continue;
                }

                errors.Add(new AnimalError(errorCode, string.IsNullOrWhiteSpace(errorText) ? errorCode : errorText, CtsErrorSource, at));
                changed = true;
            }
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
