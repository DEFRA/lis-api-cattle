// <copyright file="MoveBundleApplication.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Validation;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// Applies the animals of one move bundle to LIS (LREG-1061): checks each animal against where LIS says it is, and
/// starts or confirms its journey. The caller holds the lock on the animals and saves the result in one transaction.
/// </summary>
/// <remarks>
/// A keeper can only confirm their own side of a journey.
/// <list type="bullet">
/// <item><b>On</b> to holding H: confirms a journey expecting an on to H, or the journey of an animal that went off a
/// holding and has not arrived anywhere yet; otherwise starts a journey with the on confirmed and the off expected
/// from the holding the animal was on. The animal is then on H. It is turned down if it is already on H, or is dead
/// (unless the on completes its death journey).</item>
/// <item><b>Off</b> holding H: confirms a journey expecting an off from H (the buyer reported first); otherwise, if the
/// animal is on H, starts a journey with the off confirmed and the destination not yet known, and the animal is on no
/// holding until it arrives. It is turned down if the animal is not on H, or is dead.</item>
/// <item><b>Death</b> (an off): as an off, and the animal is then dead, from the date it went off.</item>
/// </list>
/// A move is never turned down for being reported late.
/// </remarks>
internal sealed class MoveBundleApplication
{
    private readonly Dictionary<string, Animal> animals;
    private readonly List<Movement> journeys;
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);
    private readonly string cph;
    private readonly bool isOn;
    private readonly bool isDeath;
    private readonly DateTimeOffset now;

    private MoveBundleApplication(Submission submission, MoveBundleRequest bundle, Dictionary<string, Animal> animals, List<Movement> journeys, DateTimeOffset now)
    {
        Submission = submission;
        cph = submission.CountyParishHolding;
        isOn = string.Equals(bundle.Direction.Trim(), MoveBundleRequestValidator.OnDirection, StringComparison.OrdinalIgnoreCase);
        isDeath = MoveBundleRequestValidator.IsDeath(bundle.Reason);
        this.animals = animals;
        this.journeys = journeys;
        this.now = now;
    }

    /// <summary>Gets the move submission that records the bundle and each animal's outcome.</summary>
    public Submission Submission { get; }

    /// <summary>Gets the animals LIS accepted, in the order they were applied: these are sent to CTS.</summary>
    public List<AnimalMoveRequest> Accepted { get; } = [];

    /// <summary>Gets the journeys this bundle started, to be added to the context.</summary>
    public List<Movement> NewMovements { get; } = [];

    /// <summary>Gets the animals that died in this bundle, whose ear tags must be made dead.</summary>
    public List<Animal> Died { get; } = [];

    /// <summary>
    /// Creates the move submission and loads, tracked, the bundle's animals and their unfinished journeys.
    /// </summary>
    /// <param name="dbContext">The context, inside the transaction that holds the lock on the animals.</param>
    /// <param name="message">The queued bundle.</param>
    /// <param name="earTags">The bundle's ear tags in CTS form.</param>
    /// <param name="now">When the bundle is applied.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The application, ready for <see cref="Animal"/> to be called for each animal.</returns>
    public static async Task<MoveBundleApplication> LoadAsync(
        DbContext dbContext,
        MoveBundleMessage message,
        IReadOnlyCollection<string> earTags,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var bundle = message.Bundle;
        var submittedBy = string.IsNullOrWhiteSpace(bundle.SubmittedBy) ? RegistrationBundleMapper.DefaultSubmittedBy : bundle.SubmittedBy.Trim();
        var submission = new Submission(
            reference: message.SubmissionId,
            clientReference: bundle.ClientReference,
            countyParishHolding: bundle.Holding.Cph.Trim(),
            submittedBy: submittedBy,
            status: Statuses.Submitted,
            type: SubmissionTypes.Move);
        submission.RecordCorrelationId(message.CorrelationId);

        // An animal is found by any of its tags, so a move reported on an old tag still finds it.
        var animals = await dbContext.Set<Animal>().FindByEarTagsAsync(earTags, cancellationToken);

        var animalIds = animals.Values.Select(a => a.Id).Distinct().ToList();
        var journeys = await dbContext.Set<Movement>()
            .Where(m => animalIds.Contains(m.AnimalId)
                && (m.OnStatus == null || m.OnStatus == MovementSideStatuses.Expected || m.OffStatus == MovementSideStatuses.Expected))
            .ToListAsync(cancellationToken);

        return new MoveBundleApplication(submission, bundle, animals, journeys, now);
    }

    /// <summary>
    /// Applies one animal of the bundle, recording it on the submission as submitted, or as an error with the
    /// reason LIS turned it down.
    /// </summary>
    /// <param name="earTag">The animal's ear tag in CTS form.</param>
    /// <param name="request">The animal's move as the caller sent it.</param>
    public void Animal(string earTag, AnimalMoveRequest request)
    {
        var item = Submission.AddAnimal(earTag: request.EarTag, status: Statuses.Submitted);

        string? rejection;
        if (!seen.Add(earTag))
        {
            rejection = ValidationRuleCodes.Ctws204;
        }
        else if (!animals.TryGetValue(earTag, out var animal))
        {
            rejection = MoveRuleCodes.AnimalNotFound;
        }
        else
        {
            rejection = isOn ? On(animal, request.DateOfMove) : Off(animal, request.DateOfMove, request.Death);
        }

        if (rejection is null)
        {
            Accepted.Add(request);
            return;
        }

        var text = rejection == ValidationRuleCodes.Ctws204
            ? ValidationRuleCodes.GetDescription(rejection)
            : MoveRuleCodes.GetDescription(rejection);
        item.MarkAsError(rejection, text);
    }

    private string? On(Animal animal, DateOnly date)
    {
        var expectedHere = journeys.Find(j => j.AnimalId == animal.Id
            && j.OnStatus == MovementSideStatuses.Expected
            && string.Equals(j.OnCph, cph, StringComparison.Ordinal));

        if (animal.IsDead)
        {
            // The slaughterhouse or knackers yard completing the dead animal's death journey.
            var death = expectedHere is { Reason: MovementReasons.Death }
                ? expectedHere
                : journeys.Find(j => j.AnimalId == animal.Id && j.Reason == MovementReasons.Death && j.OnStatus is null);
            if (death is null)
            {
                return MoveRuleCodes.AnimalDead;
            }

            Confirm(death);
            return null;
        }

        if (expectedHere is not null)
        {
            Confirm(expectedHere);
            animal.PlaceOnHolding(cph, date, now);
            return null;
        }

        if (string.Equals(animal.CurrentCph, cph, StringComparison.Ordinal))
        {
            return MoveRuleCodes.AlreadyOnHolding;
        }

        var inTransit = animal.CurrentCph is null
            ? journeys
                .Where(j => j.AnimalId == animal.Id && j.OnStatus is null && j.OffStatus == MovementSideStatuses.Confirmed)
                .OrderByDescending(j => j.OffDate)
                .ThenByDescending(j => j.CreatedAt)
                .FirstOrDefault()
            : null;

        if (inTransit is not null)
        {
            Confirm(inTransit);
        }
        else
        {
            Start(Movement.ReportedOn(animal, animal.CurrentCph, cph, date, Submission, Submission.SubmittedBy, now));
        }

        animal.PlaceOnHolding(cph, date, now);
        return null;

        void Confirm(Movement journey) => journey.ConfirmOn(cph, date, Submission, Submission.SubmittedBy, now);
    }

    private string? Off(Animal animal, DateOnly date, DeathRequest? death)
    {
        if (animal.IsDead)
        {
            return MoveRuleCodes.AnimalDead;
        }

        // The buyer reported first, so the journey is waiting for this keeper to confirm the off. The animal is
        // already on the buyer's holding, so its location does not change.
        var expectedHere = journeys
            .Where(j => j.AnimalId == animal.Id
                && j.OffStatus == MovementSideStatuses.Expected
                && string.Equals(j.OffCph, cph, StringComparison.Ordinal))
            .OrderBy(j => j.CreatedAt)
            .FirstOrDefault();

        if (expectedHere is not null)
        {
            expectedHere.ConfirmOff(date, isDeath, Submission, Submission.SubmittedBy, now);
        }
        else if (string.Equals(animal.CurrentCph, cph, StringComparison.Ordinal))
        {
            var reason = isDeath ? MovementReasons.Death : MovementReasons.Move;
            Start(Movement.ReportedOff(animal, reason, cph, date, Submission, Submission.SubmittedBy, now));
            if (!isDeath)
            {
                animal.TakeOffHolding(date, now);
            }
        }
        else
        {
            return MoveRuleCodes.NotOnHolding;
        }

        if (isDeath)
        {
            animal.RecordDeath(death?.DateOfDeath ?? date, now, death?.Cph, death?.Reason);
            Died.Add(animal);
        }

        return null;
    }

    private void Start(Movement journey)
    {
        journeys.Add(journey);
        NewMovements.Add(journey);
    }
}
