// <copyright file="EarTag.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// An ear tag number issued to a holding (CPH). The number is printed on two physical tags, one per ear, held in
/// <see cref="Pieces"/> with their order details. The status belongs to the number.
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
/// transition: it only counts a reprint of one piece of a used tag.
/// </summary>
public class EarTag
{
    private readonly List<EarTagPiece> pieces = [];

    public EarTag(string tag, string cph, EarTagStatus status = EarTagStatus.New)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        ArgumentException.ThrowIfNullOrWhiteSpace(cph);

        if (!Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown ear tag status.");
        }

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

    public long Id { get; }

    public string Tag { get; private set; }

    public EarTagStatus Status { get; private set; }

    public string Cph { get; private set; }

    /// <summary>Gets the ID of the <c>eartag.country</c> lookup row, when recorded.</summary>
    public short? CountryId { get; private set; }

    public string? Herd { get; private set; }

    /// <summary>Gets the ID of the <c>eartag.colour</c> lookup row, when recorded.</summary>
    public short? ColourId { get; private set; }

    /// <summary>Gets why the current status was set, when a reason was given.</summary>
    public string? StatusReason { get; private set; }

    /// <summary>Gets who set the current status, when it was set through the API.</summary>
    public string? StatusChangedBy { get; private set; }

    /// <summary>Gets the physical tags printed with this number, one per ear.</summary>
    public IReadOnlyCollection<EarTagPiece> Pieces => pieces;

    /// <summary>Gets a value indicating whether the tag can be allocated to an animal: only a new tag can.</summary>
    public bool IsAvailable => Status == EarTagStatus.New;

    /// <summary>
    /// Creates a new (available) tag number issued to a holding, as the LUIS feed reports it. Its pieces are added
    /// with <see cref="AddPiece"/>.
    /// </summary>
    /// <param name="tag">The tag number.</param>
    /// <param name="cph">The holding it was issued to.</param>
    /// <param name="herd">The herd mark, if given.</param>
    /// <param name="countryId">The <c>eartag.country</c> lookup row, if known.</param>
    /// <param name="colourId">The <c>eartag.colour</c> lookup row, if known.</param>
    /// <param name="issuedBy">Who issued it, recorded as the author of its first status.</param>
    /// <returns>The tag.</returns>
    public static EarTag Issue(string tag, string cph, string? herd, short? countryId, short? colourId, string issuedBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuedBy);

        return new EarTag(tag, cph)
        {
            Herd = string.IsNullOrWhiteSpace(herd) ? null : herd.Trim(),
            CountryId = countryId,
            ColourId = colourId,
            StatusChangedBy = issuedBy.Trim(),
        };
    }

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

    /// <summary>Finds the piece for one ear.</summary>
    /// <param name="forTag">Which ear: 1 or 2.</param>
    /// <returns>The piece, or <see langword="null"/> when the number has no piece for that ear.</returns>
    public EarTagPiece? Piece(short forTag) => pieces.SingleOrDefault(p => p.ForTag == forTag);

    /// <summary>Adds the physical tag for one ear.</summary>
    /// <param name="piece">The piece; its ear must not have one already.</param>
    public void AddPiece(EarTagPiece piece)
    {
        ArgumentNullException.ThrowIfNull(piece);

        if (Piece(piece.ForTag) is not null)
        {
            throw new InvalidOperationException($"Ear tag '{Tag}' already has a piece for ear {piece.ForTag}.");
        }

        pieces.Add(piece);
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
    /// Records a replica: the feed reports that one piece of a living animal's tag was reprinted with the same number,
    /// and how many times that piece has been reprinted in all. The status does not change, so nothing is added to
    /// the history.
    /// </summary>
    /// <param name="forTag">The ear whose piece was reprinted.</param>
    /// <param name="replicaCount">The total number of reprints of that piece, as the feed reports it.</param>
    public void RecordReplica(short forTag, int replicaCount)
    {
        if (Status != EarTagStatus.Used)
        {
            throw new EarTagTransitionException(Tag, Status, "replicated");
        }

        var piece = Piece(forTag)
            ?? throw new InvalidOperationException($"Ear tag '{Tag}' has no piece for ear {forTag} to replicate.");

        piece.RecordReplicaCount(replicaCount);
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
