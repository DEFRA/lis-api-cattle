// <copyright file="EarTag.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// An ear tag issued to a holding (CPH). The order details come from the raw tag data and are read-only here.
/// The status changes only through the methods below, which enforce the allowed transitions:
/// <list type="bullet">
/// <item>new → used (<see cref="MarkUsed"/>)</item>
/// <item>new → cancelled (<see cref="Cancel"/>)</item>
/// <item>cancelled → new, when it was cancelled by mistake (<see cref="Reinstate"/>)</item>
/// <item>used → dead (<see cref="RecordDeath"/>)</item>
/// <item>dead → used, when the animal is found alive (<see cref="Resurrect"/>)</item>
/// </list>
/// Each transition is recorded in <c>eartag.eartag_history</c> by a database trigger, with
/// <see cref="StatusReason"/> and <see cref="StatusChangedBy"/>. A replica (<see cref="RecordReplica"/>) is not a
/// transition: it only counts a reprint of a used tag.
/// </summary>
public class EarTag
{
    public EarTag(string tag, string cph, EarTagStatus status = EarTagStatus.New)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        ArgumentException.ThrowIfNullOrWhiteSpace(cph);

        if (!Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown ear tag status.");
        }

        Id = Guid.NewGuid();
        Tag = Normalise(tag);
        Cph = cph.Trim();
        Status = status;
    }

    // For EF Core materialisation.
    private EarTag()
    {
        Tag = string.Empty;
        Cph = string.Empty;
    }

    public Guid Id { get; private set; }

    public string Tag { get; private set; }

    public EarTagStatus Status { get; private set; }

    public string Cph { get; private set; }

    public int? Country { get; }

    public string? Herd { get; }

    public int? ForTag { get; }

    public EarTagOrderType? OrderType { get; }

    public DateTimeOffset? OrderDate { get; }

    public string? DefraRef { get; }

    public int? Colour { get; }

    public Guid? ManufacturerId { get; }

    public Guid? TagSpecificationId { get; }

    /// <summary>Gets why the current status was set, when a reason was given.</summary>
    public string? StatusReason { get; private set; }

    /// <summary>Gets who set the current status, when it was set through the API.</summary>
    public string? StatusChangedBy { get; private set; }

    /// <summary>Gets how many times the tag has been reprinted (replicas reported by the feed).</summary>
    public int ReprintCount { get; private set; }

    /// <summary>Gets a value indicating whether the tag can be allocated to an animal: only a new tag can.</summary>
    public bool IsAvailable => Status == EarTagStatus.New;

    /// <summary>
    /// Puts an ear tag into the form it is stored in: no whitespace, upper case.
    /// </summary>
    /// <param name="tag">The ear tag as entered, for example <c>uk 123456 700001</c>.</param>
    /// <returns>The stored form, for example <c>UK123456700001</c>.</returns>
    public static string Normalise(string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return string.Concat(tag.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
    }

    /// <summary>Allocates a new tag to an animal.</summary>
    /// <param name="changedBy">Who allocated it.</param>
    public void MarkUsed(string changedBy) =>
        Transition(EarTagStatus.New, EarTagStatus.Used, "used", reason: null, changedBy);

    /// <summary>Cancels a new tag. Cancelled is final unless the tag is reinstated.</summary>
    /// <param name="reason">Why it was cancelled, for example lost or damaged.</param>
    /// <param name="changedBy">Who cancelled it.</param>
    public void Cancel(string reason, string changedBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Transition(EarTagStatus.New, EarTagStatus.Cancelled, "cancelled", reason, changedBy);
    }

    /// <summary>Un-cancels a tag that was cancelled by mistake, making it new (available) again.</summary>
    /// <param name="reason">Why it was reinstated, if given.</param>
    /// <param name="changedBy">Who reinstated it.</param>
    public void Reinstate(string? reason, string changedBy) =>
        Transition(EarTagStatus.Cancelled, EarTagStatus.New, "reinstated", reason, changedBy);

    /// <summary>Records that the animal wearing the tag has died.</summary>
    /// <param name="reason">Any detail about the death, if given.</param>
    /// <param name="changedBy">Who recorded it.</param>
    public void RecordDeath(string? reason, string changedBy) =>
        Transition(EarTagStatus.Used, EarTagStatus.Dead, "recorded as dead", reason, changedBy);

    /// <summary>Puts a dead tag back in use because its animal, believed dead, has been found alive.</summary>
    /// <param name="reason">Why, if given.</param>
    /// <param name="changedBy">Who resurrected it.</param>
    public void Resurrect(string? reason, string changedBy) =>
        Transition(EarTagStatus.Dead, EarTagStatus.Used, "resurrected", reason, changedBy);

    /// <summary>
    /// Counts a replica: the feed reports that a living animal's tag was reprinted with the same number. The status
    /// does not change, so nothing is added to the history.
    /// </summary>
    public void RecordReplica()
    {
        if (Status != EarTagStatus.Used)
        {
            throw new EarTagTransitionException(Tag, Status, "replicated");
        }

        ReprintCount++;
    }

    private void Transition(EarTagStatus from, EarTagStatus to, string action, string? reason, string changedBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(changedBy);

        if (Status != from)
        {
            throw new EarTagTransitionException(Tag, Status, action);
        }

        Status = to;
        StatusReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        StatusChangedBy = changedBy.Trim();
    }
}
