// <copyright file="RegistrationBundleHandler.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Registration;

using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Extensions;
using Defra.Livestock.Api.Models.Requests;
using Defra.Livestock.Api.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Stores a queued registration bundle in LIS. It is safe to run for the same message more than once, and on several
/// instances at the same time.
/// </summary>
/// <remarks>
/// The bundle and its animals are stored in one transaction, keyed by the submission ID that the API gave the
/// bundle, so a redelivered message does not store a second bundle. The same transaction creates a pending animal
/// record for each animal whose ear tag is not already allocated (LREG-1003), links it to its parents' records (and
/// any calves already recorded against its tag to it), puts it on the birth holding and records its birth journey
/// (LREG-1061). The animals stay pending until their passports are issued. CTS is told
/// about the births through the cattle events, after this returns (Integrations.Cts). A database failure is thrown,
/// so that the message is left on the queue and retried.
/// </remarks>
public partial class RegistrationBundleHandler(
    DbContext dbContext,
    TimeProvider timeProvider,
    ILogger<RegistrationBundleHandler> logger)
    : IRegistrationBundleHandler
{
    private readonly TimeProvider timeProvider = timeProvider.ThrowIfNull();

    /// <summary>
    /// Initializes a new instance of the <see cref="RegistrationBundleHandler"/> class with the read-write context.
    /// </summary>
    /// <param name="dbContext">The read-write Postgres context.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public RegistrationBundleHandler(
        CattleDbContext dbContext,
        TimeProvider timeProvider,
        ILogger<RegistrationBundleHandler> logger)
        : this((DbContext)dbContext, timeProvider, logger)
    {
    }

    /// <inheritdoc />
    public async Task<RegistrationBundleOutcome> HandleAsync(RegistrationBundleMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(message.Bundle);

        // A retrying execution strategy rejects a transaction it does not own, so the store runs as one retriable unit.
        var strategy = dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(ct => StoreAsync(message, ct), cancellationToken);
    }

    // The animal is recorded whatever its breed and sex: a breed code that names no breed leaves the breed empty, with
    // the code kept in a CTWS014 error, and a sex that is not recognised is unknown.
    // Its identity links the tag to the issued tag when LIS issued it; a tag LIS did not issue is recorded unlinked.
    private static Animal NewAnimal(SubmissionAnimal submissionAnimal, string earTag, Dictionary<string, Breed> breeds, EarTag? issuedTag, DateTimeOffset now)
    {
        var breedCode = submissionAnimal.Breed?.Trim();
        var breed = breedCode is not null && breeds.TryGetValue(breedCode, out var found) ? found : null;
        var animal = new Animal(submissionAnimal, earTag, breed, Sex.IdFor(submissionAnimal.Sex) ?? Sex.UnknownId, issuedTag);

        if (breed is null && !string.IsNullOrWhiteSpace(submissionAnimal.Breed))
        {
            animal.AddError(
                ValidationRuleCodes.Ctws014,
                ValidationRuleCodes.GetDescription(ValidationRuleCodes.Ctws014),
                now,
                invalidValue: submissionAnimal.Breed);
        }

        return animal;
    }

    /// <summary>
    /// The animal's status drives its ear tag: each new animal's issued tag (the one its identity links to) is used,
    /// and an animal registered after it died has its tag used, then dead. A tag that is not new is left as it is.
    /// </summary>
    private static void MarkEarTagsUsed(List<Animal> animals, string changedBy)
    {
        foreach (var animal in animals)
        {
            if (animal.CurrentIdentity?.IssuedTag is not { Status: EarTagStatus.New } issued)
            {
                continue;
            }

            issued.MarkUsed(changedBy);
            if (animal.IsDead)
            {
                issued.RecordDeath("registered dead", changedBy);
            }
        }
    }

    private async Task<RegistrationBundleOutcome> StoreAsync(RegistrationBundleMessage message, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();

        if (await dbContext.Set<Submission>().AnyAsync(s => s.Reference == message.SubmissionId, cancellationToken))
        {
            LogBundleAlreadyStored(message.SubmissionId);
            return RegistrationBundleOutcome.AlreadyStored;
        }

        var submission = RegistrationBundleMapper.ToSubmission(message);
        var animals = await CreateAnimalRecordsAsync(submission, cancellationToken);
        await AnimalLineage.LinkParentsAsync(dbContext, animals, cancellationToken);
        if (animals.Count == 0)
        {
            // LIS turned down every animal, so nothing was registered.
            submission.MarkAsError();
        }

        var births = RecordBirths(animals, submission);
        var deaths = RecordDeaths(animals, message.Bundle, submission);
        MarkEarTagsUsed(animals, submission.SubmittedBy);
        await dbContext.Set<Submission>().AddAsync(submission, cancellationToken);
        await dbContext.Set<Animal>().AddRangeAsync(animals, cancellationToken);
        await dbContext.Set<Movement>().AddRangeAsync(births, cancellationToken);
        await dbContext.Set<Movement>().AddRangeAsync(deaths, cancellationToken);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            LogBundleStored(submission.Reference, submission.Animals.Count);
            LogAnimalRecordsCreated(submission.Reference, animals.Count, submission.Animals.Count - animals.Count);
            return RegistrationBundleOutcome.Stored;
        }
        catch (DbUpdateException)
        {
            if (!await StoredByAnotherInstanceAsync(message.SubmissionId, cancellationToken))
            {
                throw;
            }

            // Another instance stored the same message first (a redelivery racing this one).
            LogBundleAlreadyStored(message.SubmissionId);
            return RegistrationBundleOutcome.AlreadyStored;
        }
    }

    /// <summary>
    /// Puts each new animal on its birth holding, with a confirmed birth journey (LREG-1061). An animal with no date
    /// of birth is placed from the day the bundle was stored.
    /// </summary>
    private List<Movement> RecordBirths(List<Animal> animals, Submission submission)
    {
        var now = timeProvider.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        return animals.ConvertAll(animal =>
        {
            var born = animal.DateBirth ?? today;
            animal.RecordBirth(submission.CountyParishHolding, born, now);
            return Movement.Birth(animal, submission.CountyParishHolding, born, submission, submission.SubmittedBy, now);
        });
    }

    /// <summary>
    /// Records the death of each new animal the bundle says has died (an animal registered after it died), with a
    /// death journey off its birth holding, as a death move would record it.
    /// </summary>
    private List<Movement> RecordDeaths(List<Animal> animals, RegistrationBundleRequest bundle, Submission submission)
    {
        var deathsByEarTag = new Dictionary<string, DeathRequest>(StringComparer.Ordinal);
        foreach (var requested in bundle.Animals)
        {
            if (requested.Death is not null && CtsFormat.EarTag(requested.EarTag) is { } earTag)
            {
                deathsByEarTag.TryAdd(earTag, requested.Death);
            }
        }

        var now = timeProvider.GetUtcNow();
        var journeys = new List<Movement>();
        foreach (var animal in animals)
        {
            if (!deathsByEarTag.TryGetValue(animal.EarTag, out var death))
            {
                continue;
            }

            var birthCph = animal.BirthCph ?? submission.CountyParishHolding;
            animal.RecordDeath(death.DateOfDeath, now, death.Cph, death.Reason);
            journeys.Add(Movement.ReportedOff(animal, MovementReasons.Death, birthCph, death.DateOfDeath, submission, submission.SubmittedBy, now));
        }

        return journeys;
    }

    /// <summary>
    /// Creates the pending animal record for each animal in the bundle. An ear tag identifies one animal across every submission, so an animal whose tag is already
    /// allocated (any animal is, or was, known by it), or repeated earlier in the same bundle, gets no record and is
    /// marked as errored with the CTWS code the API's validation uses. If another bundle allocates the same tag at the
    /// same time, the unique ear tag index fails the save, and the retried message finds the tag allocated.
    /// </summary>
    private async Task<List<Animal>> CreateAnimalRecordsAsync(Submission submission, CancellationToken cancellationToken)
    {
        var earTags = submission.Animals
            .Select(a => CtsFormat.EarTag(a.EarTag))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // A tag any animal is, or was, known by is allocated.
        var allocated = (await dbContext.Set<Animal>()
            .AsNoTracking()
            .FindByEarTagsAsync(earTags, cancellationToken))
            .Keys
            .ToHashSet(StringComparer.Ordinal);

        // The issued tags the bundle's tags match and no animal is linked to yet. Tracked, so the caller's save writes
        // their status changes. LIS holds issued tags without spaces.
        var normalisedTags = earTags.ConvertAll(EarTag.Normalise);
        var issuedTags = await dbContext.Set<EarTag>()
            .Where(t => normalisedTags.Contains(t.Tag) && !dbContext.Set<AnimalIdentity>().Any(i => i.EarTagId == t.Id))
            .ToDictionaryAsync(t => t.Tag, StringComparer.Ordinal, cancellationToken);

        var breedCodes = submission.Animals
            .Select(a => a.Breed?.Trim())
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var breeds = await dbContext.Set<Breed>()
            .Where(b => breedCodes.Contains(b.Code))
            .ToDictionaryAsync(b => b.Code, StringComparer.Ordinal, cancellationToken);

        var now = timeProvider.GetUtcNow();
        var animals = new List<Animal>();
        foreach (var submissionAnimal in submission.Animals)
        {
            var earTag = CtsFormat.EarTag(submissionAnimal.EarTag);
            var rejection = earTag switch
            {
                null => ValidationRuleCodes.Ctws003,
                _ when allocated.Contains(earTag) && animals.Exists(a => a.EarTag == earTag) => ValidationRuleCodes.Ctws204,
                _ when allocated.Contains(earTag) => ValidationRuleCodes.Ctws192,
                _ => null,
            };

            if (rejection is not null)
            {
                submissionAnimal.MarkAsError(rejection, ValidationRuleCodes.GetDescription(rejection));
                continue;
            }

            // Taken from the list, so two spellings of one tag in the bundle cannot both link to it.
            issuedTags.Remove(EarTag.Normalise(earTag!), out var issuedTag);
            animals.Add(NewAnimal(submissionAnimal, earTag!, breeds, issuedTag, now));
            allocated.Add(earTag!);
        }

        return animals;
    }

    private async Task<bool> StoredByAnotherInstanceAsync(Guid submissionId, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        return await dbContext.Set<Submission>().AnyAsync(s => s.Reference == submissionId, cancellationToken);
    }
}
