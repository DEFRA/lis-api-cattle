// <copyright file="Movement.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// One journey of an animal (LREG-1061): off one holding (the off side) and on to another (the on side), recorded
/// together. Each side is reported by its own keeper, usually in a different bundle, so each side keeps its own date,
/// report time, confirmation status, confirmer, submission and CTS sync state.
/// </summary>
/// <remarks>
/// A keeper can only confirm their own side. Reporting an off or an on either starts a journey, with the other side
/// <see cref="MovementSideStatuses.Expected"/> where it can be inferred, or confirms the side a journey was already
/// expecting. Every change to a side's status is written to <c>movement_history</c> by a database trigger, with
/// <see cref="LastChangedBy"/>.
/// </remarks>
public class Movement
{
    private readonly List<MovementError> errors = [];

    // For EF Core materialisation.
    private Movement()
    {
    }

    private Movement(Animal animal, string reason, string changedBy, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(animal);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentException.ThrowIfNullOrWhiteSpace(changedBy);

        Animal = animal;
        AnimalId = animal.Id;
        Reason = reason;
        LastChangedBy = changedBy;
        CreatedAt = at;
    }

    /// <summary>Gets the ID, assigned by the database when the movement is first saved.</summary>
    public long Id { get; }

    public long AnimalId { get; }

    /// <summary>Gets the animal, when it is loaded or the movement is new.</summary>
    public Animal? Animal { get; private set; }

    /// <summary>Gets why the animal made the journey (see <see cref="MovementReasons"/>).</summary>
    public string Reason { get; private set; } = string.Empty;

    public string? OffCph { get; private set; }

    /// <summary>Gets the date the animal went off <see cref="OffCph"/>, once its keeper reports it.</summary>
    public DateOnly? OffDate { get; private set; }

    public DateTimeOffset? OffReportedAt { get; private set; }

    /// <summary>Gets the off side's confirmation status (see <see cref="MovementSideStatuses"/>), or <see langword="null"/> when there is no off side.</summary>
    public string? OffStatus { get; private set; }

    public DateTimeOffset? OffConfirmedAt { get; private set; }

    public string? OffConfirmedBy { get; private set; }

    public long? OffSubmissionId { get; private set; }

    /// <summary>Gets the bundle that reported the off side, when it is loaded or was set by this instance.</summary>
    public Submission? OffSubmission { get; private set; }

    /// <summary>Gets whether CTS has been told about the off side (see <see cref="CtsStatuses"/>).</summary>
    public string? OffCtsStatus { get; private set; }

    public string? OffCtsError { get; private set; }

    public string? OnCph { get; private set; }

    /// <summary>Gets the date the animal went on to <see cref="OnCph"/>, once its keeper reports it.</summary>
    public DateOnly? OnDate { get; private set; }

    public DateTimeOffset? OnReportedAt { get; private set; }

    /// <summary>Gets the on side's confirmation status (see <see cref="MovementSideStatuses"/>), or <see langword="null"/> while the destination is not known.</summary>
    public string? OnStatus { get; private set; }

    public DateTimeOffset? OnConfirmedAt { get; private set; }

    public string? OnConfirmedBy { get; private set; }

    public long? OnSubmissionId { get; private set; }

    /// <summary>Gets the bundle that reported the on side, when it is loaded or was set by this instance.</summary>
    public Submission? OnSubmission { get; private set; }

    /// <summary>Gets whether CTS has been told about the on side (see <see cref="CtsStatuses"/>).</summary>
    public string? OnCtsStatus { get; private set; }

    public string? OnCtsError { get; private set; }

    /// <summary>Gets who made the latest change; the history trigger records it against the side that changed.</summary>
    public string LastChangedBy { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    /// <summary>Gets the rules the journey broke. They never stop it being recorded, but block some later actions.</summary>
    public IReadOnlyCollection<MovementError> Errors => errors.AsReadOnly();

    /// <summary>Gets a value indicating whether the journey is still waiting for its on side to be confirmed.</summary>
    public bool IsAwaitingOn => OnStatus is null or MovementSideStatuses.Expected;

    /// <summary>
    /// The birth journey: only an on side, at the birth holding, confirmed by the registration. CTS is told about a
    /// birth by the registration's Birth request, so the side has no CTS status of its own.
    /// </summary>
    /// <param name="animal">The animal.</param>
    /// <param name="cph">The birth holding.</param>
    /// <param name="dateOfBirth">The date of birth.</param>
    /// <param name="submission">The registration submission.</param>
    /// <param name="confirmedBy">Who submitted the registration.</param>
    /// <param name="at">When the registration was stored.</param>
    /// <returns>The movement, not yet saved.</returns>
    public static Movement Birth(Animal animal, string cph, DateOnly dateOfBirth, Submission submission, string confirmedBy, DateTimeOffset at)
    {
        var movement = new Movement(animal, MovementReasons.Birth, confirmedBy, at);
        movement.SetOn(cph, dateOfBirth, MovementSideStatuses.Confirmed, submission, confirmedBy, at, ctsStatus: null);
        return movement;
    }

    /// <summary>
    /// Starts a journey from the seller's report: the off side is confirmed, and the destination is not known until
    /// the buyer reports it.
    /// </summary>
    /// <param name="animal">The animal.</param>
    /// <param name="reason">A <see cref="MovementReasons.Move"/> or <see cref="MovementReasons.Death"/>.</param>
    /// <param name="cph">The holding the animal went off.</param>
    /// <param name="date">The date it went off.</param>
    /// <param name="submission">The bundle that reported it.</param>
    /// <param name="confirmedBy">Who reported it.</param>
    /// <param name="at">When it was reported.</param>
    /// <returns>The movement, not yet saved.</returns>
    public static Movement ReportedOff(Animal animal, string reason, string cph, DateOnly date, Submission submission, string confirmedBy, DateTimeOffset at)
    {
        var movement = new Movement(animal, reason, confirmedBy, at);
        movement.SetOff(cph, date, MovementSideStatuses.Confirmed, submission, confirmedBy, at, CtsStatuses.Pending);
        return movement;
    }

    /// <summary>
    /// Starts a journey from the buyer's report: the on side is confirmed, and the off side is expected from the
    /// holding the animal was on, until that keeper reports it.
    /// </summary>
    /// <param name="animal">The animal.</param>
    /// <param name="expectedOffCph">The holding the animal was on, or <see langword="null"/> if it was on none.</param>
    /// <param name="cph">The holding the animal went on to.</param>
    /// <param name="date">The date it went on.</param>
    /// <param name="submission">The bundle that reported it.</param>
    /// <param name="confirmedBy">Who reported it.</param>
    /// <param name="at">When it was reported.</param>
    /// <returns>The movement, not yet saved.</returns>
    public static Movement ReportedOn(Animal animal, string? expectedOffCph, string cph, DateOnly date, Submission submission, string confirmedBy, DateTimeOffset at)
    {
        var movement = new Movement(animal, MovementReasons.Move, confirmedBy, at);
        if (!string.IsNullOrWhiteSpace(expectedOffCph))
        {
            movement.OffCph = expectedOffCph;
            movement.OffStatus = MovementSideStatuses.Expected;
        }

        movement.SetOn(cph, date, MovementSideStatuses.Confirmed, submission, confirmedBy, at, CtsStatuses.Pending);
        return movement;
    }

    /// <summary>
    /// The seller confirms the off side this journey was expecting from their holding (the buyer reported first).
    /// </summary>
    /// <param name="date">The date the animal went off.</param>
    /// <param name="death">Whether the seller reported it as a death move, which makes the journey a death.</param>
    /// <param name="submission">The bundle that reported it.</param>
    /// <param name="confirmedBy">Who reported it.</param>
    /// <param name="at">When it was reported.</param>
    public void ConfirmOff(DateOnly date, bool death, Submission submission, string confirmedBy, DateTimeOffset at)
    {
        if (OffStatus != MovementSideStatuses.Expected)
        {
            throw new InvalidOperationException($"Movement {Id} is not expecting an off to be confirmed (off is {OffStatus ?? "absent"}).");
        }

        SetOff(OffCph!, date, MovementSideStatuses.Confirmed, submission, confirmedBy, at, CtsStatuses.Pending);
        UpdatedAt = at;
        if (death)
        {
            Reason = MovementReasons.Death;
        }
    }

    /// <summary>
    /// The buyer confirms the on side: the journey either had no destination yet (the seller reported first) or
    /// was expecting this holding.
    /// </summary>
    /// <param name="cph">The holding the animal went on to.</param>
    /// <param name="date">The date it went on.</param>
    /// <param name="submission">The bundle that reported it.</param>
    /// <param name="confirmedBy">Who reported it.</param>
    /// <param name="at">When it was reported.</param>
    public void ConfirmOn(string cph, DateOnly date, Submission submission, string confirmedBy, DateTimeOffset at)
    {
        if (!IsAwaitingOn || (OnStatus == MovementSideStatuses.Expected && !string.Equals(OnCph, cph, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"Movement {Id} is not expecting an on to {cph}.");
        }

        SetOn(cph, date, MovementSideStatuses.Confirmed, submission, confirmedBy, at, CtsStatuses.Pending);
        UpdatedAt = at;
    }

    /// <summary>
    /// Records what CTS said about the side a bundle reported (see <see cref="CtsStatuses"/>). A final answer is
    /// never undone by a later <see cref="CtsStatuses.Sent"/>, so recording the same outcome again changes nothing.
    /// </summary>
    /// <param name="submissionId">The bundle that reported the side.</param>
    /// <param name="status">What CTS said.</param>
    /// <param name="error">The CTS error, when it rejected or failed the side.</param>
    /// <param name="at">When the outcome was recorded.</param>
    /// <returns><see langword="true"/> if the movement changed.</returns>
    public bool RecordCtsOutcome(long submissionId, string status, string? error, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        var errorText = status is CtsStatuses.Rejected or CtsStatuses.Failed ? error : null;
        var changed = false;

        if (OffSubmissionId == submissionId && OffCtsStatus is not null && Changes(OffCtsStatus, OffCtsError))
        {
            OffCtsStatus = status;
            OffCtsError = errorText;
            changed = true;
        }

        if (OnSubmissionId == submissionId && OnCtsStatus is not null && Changes(OnCtsStatus, OnCtsError))
        {
            OnCtsStatus = status;
            OnCtsError = errorText;
            changed = true;
        }

        if (changed)
        {
            UpdatedAt = at;
        }

        return changed;

        bool Changes(string current, string? currentError) =>
            !(CtsStatuses.IsFinal(current) && status == CtsStatuses.Sent)
            && (current != status || currentError != errorText);
    }

    /// <summary>
    /// Records a rule the journey broke, found by LIS validation. A rule already recorded against the journey is not
    /// recorded again.
    /// </summary>
    /// <param name="errorCode">The rule's code.</param>
    /// <param name="errorText">The rule's text.</param>
    /// <param name="at">When the error was found.</param>
    /// <returns><see langword="true"/> if the error was added.</returns>
    public bool AddError(string errorCode, string errorText, DateTimeOffset at)
    {
        if (errors.Exists(e => string.Equals(e.ErrorCode, errorCode, StringComparison.Ordinal)))
        {
            return false;
        }

        errors.Add(new MovementError(errorCode, errorText, ErrorSources.Api, at));
        return true;
    }

    private void SetOff(string cph, DateOnly date, string status, Submission submission, string confirmedBy, DateTimeOffset at, string? ctsStatus)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cph);
        ArgumentNullException.ThrowIfNull(submission);
        ArgumentException.ThrowIfNullOrWhiteSpace(confirmedBy);

        OffCph = cph;
        OffDate = date;
        OffReportedAt = at;
        OffStatus = status;
        OffConfirmedAt = at;
        OffConfirmedBy = confirmedBy;
        OffSubmission = submission;
        OffSubmissionId = submission.Id == 0 ? null : submission.Id;
        OffCtsStatus = ctsStatus;
        OffCtsError = null;
        LastChangedBy = confirmedBy;
    }

    private void SetOn(string cph, DateOnly date, string status, Submission submission, string confirmedBy, DateTimeOffset at, string? ctsStatus)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cph);
        ArgumentNullException.ThrowIfNull(submission);
        ArgumentException.ThrowIfNullOrWhiteSpace(confirmedBy);

        OnCph = cph;
        OnDate = date;
        OnReportedAt = at;
        OnStatus = status;
        OnConfirmedAt = at;
        OnConfirmedBy = confirmedBy;
        OnSubmission = submission;
        OnSubmissionId = submission.Id == 0 ? null : submission.Id;
        OnCtsStatus = ctsStatus;
        OnCtsError = null;
        LastChangedBy = confirmedBy;
    }
}
