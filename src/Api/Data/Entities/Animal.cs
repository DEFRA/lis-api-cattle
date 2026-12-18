// <copyright file="Animal.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

using Defra.Livestock.Api.Cts;

/// <summary>
/// The LIS master record for one animal (LREG-1003). Every ear tag it is known by is one of its
/// <see cref="Identities"/>, and <see cref="EarTag"/> is a copy of the current one, changed only with them. It is created in the
/// <see cref="AnimalStatus.NewId"/> state when the registration bundle that names the animal is received, and it
/// keeps a link to the submission and submission animal that created it. What CTS says about its birth is recorded
/// in <see cref="CtsStatus"/>, with any CTS errors, and never changes its status.
/// </summary>
public class Animal
{
    /// <summary>The error source for errors CTS reported.</summary>
    public const string CtsErrorSource = ErrorSources.Cts;

    private readonly List<AnimalError> errors = [];
    private readonly List<AnimalIdentity> identities = [];
    private readonly List<AnimalRelationship> relationships = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="Animal"/> class, in the <see cref="AnimalStatus.NewId"/>
    /// state, with the details received for the submission animal.
    /// </summary>
    /// <param name="submissionAnimal">The submission animal that names this animal.</param>
    /// <param name="earTag">The animal's normalised ear tag, which identifies it across every submission.</param>
    /// <param name="breed">The breed the bundle's breed code names, or <see langword="null"/> when it names none.</param>
    /// <param name="sexId">The sex the bundle gave (see <see cref="Entities.Sex"/>); unknown when not given.</param>
    /// <param name="issuedTag">
    /// The issued tag in <c>eartag.eartag</c> the ear tag matches, or <see langword="null"/> when LIS did not issue it.
    /// </param>
    public Animal(
        SubmissionAnimal submissionAnimal,
        string earTag,
        Breed? breed = null,
        short sexId = Entities.Sex.UnknownId,
        Entities.EarTag? issuedTag = null)
    {
        ArgumentNullException.ThrowIfNull(submissionAnimal);
        ArgumentException.ThrowIfNullOrWhiteSpace(earTag);

        EarTag = earTag;
        StatusId = AnimalStatus.NewId;
        StatusChangedBy = submissionAnimal.Submission?.SubmittedBy;
        CtsStatus = CtsStatuses.Pending;
        DateBirth = submissionAnimal.DateBirth;
        Breed = breed;
        BreedId = breed?.Id;
        SexId = sexId;
        Submission = submissionAnimal.Submission;
        SubmissionId = submissionAnimal.SubmissionId;
        SubmissionAnimal = submissionAnimal;
        SubmissionAnimalId = submissionAnimal.Id;
        CreatedAt = DateTimeOffset.UtcNow;

        // The animal is known by its tag from the day it was born, or from today when the date is not known.
        identities.Add(new AnimalIdentity(earTag, issuedTag, DateBirth ?? DateOnly.FromDateTime(CreatedAt.UtcDateTime), CreatedAt));

        // Its parents as declared, not yet linked to their records (see AnimalLineage.LinkParentsAsync).
        AddParent(RelationshipType.GeneticDamId, submissionAnimal.DamGeneticEarTag, name: null);
        AddParent(RelationshipType.SurrogateDamId, submissionAnimal.DamSurrogateEarTag, name: null);
        AddParent(RelationshipType.SireId, submissionAnimal.SireEarTag, submissionAnimal.SireName);
    }

    private Animal()
    {
    }

    /// <summary>Gets the ID, assigned by the database when the animal is first saved.</summary>
    public long Id { get; }

    /// <summary>
    /// Gets the animal's current ear tag in CTS form: a copy of the tag of its current identity, kept in step with
    /// <see cref="Identities"/>. Find an animal by any of its tags through the identities (see <c>AnimalFinder</c>).
    /// </summary>
    public string EarTag { get; private set; } = string.Empty;

    /// <summary>
    /// Gets the record's state (see <see cref="AnimalStatus"/>). It changes only through <see cref="StartProcessing"/>,
    /// <see cref="Activate"/>, <see cref="Suspend"/> and <see cref="Unsuspend"/>.
    /// </summary>
    public short StatusId { get; private set; }

    /// <summary>Gets the record's state, when it is loaded.</summary>
    public AnimalStatus? Status { get; }

    /// <summary>Gets why the record has its current status, when a reason was given.</summary>
    public string? StatusReason { get; private set; }

    /// <summary>Gets who gave the record its current status. The database copies it, with the reason, into the history.</summary>
    public string? StatusChangedBy { get; private set; }

    /// <summary>
    /// Gets what CTS has said about the animal's birth (see <see cref="CtsStatuses"/>), or <see langword="null"/> for
    /// an animal LIS did not register. It never changes <see cref="StatusId"/>: an animal stays new until its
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

    /// <summary>Gets the date the animal died, once it is dead.</summary>
    public DateOnly? DateOfDeath { get; private set; }

    /// <summary>
    /// Gets where the animal died, as the submission gave it: the keeper's holding, an abattoir, a vet and so on.
    /// </summary>
    public string? DeathCph { get; private set; }

    /// <summary>Gets why the animal died, as the submission gave it.</summary>
    public string? DeathReason { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the animal is dead, so cannot take part in a move. Death is not a status: an
    /// animal with a date of death is dead, whatever its status.
    /// </summary>
    public bool IsDead => DateOfDeath is not null;

    public IReadOnlyCollection<AnimalError> Errors => errors.AsReadOnly();

    /// <summary>Gets every ear tag the animal is, or was, known by, when they are loaded or the record is new.</summary>
    public IReadOnlyCollection<AnimalIdentity> Identities => identities.AsReadOnly();

    /// <summary>Gets the current identity, when the identities are loaded or the record is new.</summary>
    public AnimalIdentity? CurrentIdentity => identities.Find(i => i.IsCurrent);

    /// <summary>Gets the animal's parents, when they are loaded or the record is new.</summary>
    public IReadOnlyCollection<AnimalRelationship> Relationships => relationships.AsReadOnly();

    /// <summary>Gets the genetic dam, when the relationships are loaded and one was declared.</summary>
    public AnimalRelationship? GeneticDam => Parent(RelationshipType.GeneticDamId);

    /// <summary>Gets the surrogate dam, when the relationships are loaded and one was declared.</summary>
    public AnimalRelationship? SurrogateDam => Parent(RelationshipType.SurrogateDamId);

    /// <summary>Gets the sire, when the relationships are loaded and one was declared.</summary>
    public AnimalRelationship? Sire => Parent(RelationshipType.SireId);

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
    /// changes the ear tag to dead in the same save, because the animal's death drives it. Its status is not changed.
    /// </summary>
    /// <param name="dateOfDeath">The date it died.</param>
    /// <param name="at">When the death was recorded.</param>
    /// <param name="deathCph">Where it died, as the submission gave it.</param>
    /// <param name="reason">Why it died, as the submission gave it.</param>
    public void RecordDeath(DateOnly dateOfDeath, DateTimeOffset at, string? deathCph = null, string? reason = null)
    {
        ThrowIfDead("recorded as dead");

        DateOfDeath = dateOfDeath;
        DeathCph = string.IsNullOrWhiteSpace(deathCph) ? null : deathCph;
        DeathReason = string.IsNullOrWhiteSpace(reason) ? null : reason;
        CurrentCph = null;
        CurrentCphSince = dateOfDeath;
        UpdatedAt = at;
    }

    /// <summary>Starts processing a new record's registration: New to Processing.</summary>
    /// <param name="changedBy">Who, or what, made the change.</param>
    /// <param name="at">When the change was made.</param>
    /// <param name="reason">Why, when there is more to say.</param>
    public void StartProcessing(string changedBy, DateTimeOffset at, string? reason = null) =>
        TransitionStatus(AnimalStatus.NewId, AnimalStatus.ProcessingId, "processed", reason, changedBy, at);

    /// <summary>Makes a record whose registration was processed active: Processing to Active.</summary>
    /// <param name="changedBy">Who, or what, made the change.</param>
    /// <param name="at">When the change was made.</param>
    /// <param name="reason">Why, when there is more to say.</param>
    public void Activate(string changedBy, DateTimeOffset at, string? reason = null) =>
        TransitionStatus(AnimalStatus.ProcessingId, AnimalStatus.ActiveId, "activated", reason, changedBy, at);

    /// <summary>
    /// Suspends an active record: Active to Suspended. A record can be suspended as often as needed, mostly by hand,
    /// though some events may suspend it.
    /// </summary>
    /// <param name="reason">Why it is suspended.</param>
    /// <param name="changedBy">Who, or what, suspended it.</param>
    /// <param name="at">When the change was made.</param>
    public void Suspend(string reason, string changedBy, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        TransitionStatus(AnimalStatus.ActiveId, AnimalStatus.SuspendedId, "suspended", reason, changedBy, at);
    }

    /// <summary>Lifts a record's suspension: Suspended to Active.</summary>
    /// <param name="changedBy">Who, or what, lifted it.</param>
    /// <param name="at">When the change was made.</param>
    /// <param name="reason">Why, when there is more to say.</param>
    public void Unsuspend(string changedBy, DateTimeOffset at, string? reason = null) =>
        TransitionStatus(AnimalStatus.SuspendedId, AnimalStatus.ActiveId, "unsuspended", reason, changedBy, at);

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

    private AnimalRelationship? Parent(short relationshipTypeId) =>
        relationships.Find(r => r.RelationshipTypeId == relationshipTypeId);

    // A parent given by neither tag nor name is not recorded. The tag is kept in CTS form, as identities hold tags.
    private void AddParent(short relationshipTypeId, string? earTag, string? name)
    {
        var tag = CtsFormat.EarTag(earTag);
        if (tag is null && string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        relationships.Add(new AnimalRelationship(relationshipTypeId, tag, name, CreatedAt));
    }

    // The reason and who made the change describe the new status; the database copies them into the history.
    private void TransitionStatus(short from, short to, string action, string? reason, string changedBy, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(changedBy);

        if (StatusId != from)
        {
            throw new AnimalStatusTransitionException(EarTag, StatusId, action);
        }

        StatusId = to;
        StatusReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        StatusChangedBy = changedBy.Trim();
        UpdatedAt = at;
    }

    private void ThrowIfDead(string action)
    {
        if (IsDead)
        {
            throw new InvalidOperationException($"Animal {EarTag} is dead, so it cannot be {action}.");
        }
    }
}
