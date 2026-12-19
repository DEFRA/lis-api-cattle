// <copyright file="CattleService.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Services;

using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Interfaces;
using Defra.Livestock.Api.Models;
using Defra.Livestock.Api.Models.Responses;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.EntityFrameworkCore;

public class CattleService : ICattleService
{
    private const string Species = "Cattle";
    private const string AliveState = "Alive";
    private const string DeadState = "Dead";
    private const string GeneticDamType = "genetic";
    private const string SurrogateDamType = "surrogate";

    private readonly DbContext dbContext;
    private readonly TimeProvider timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="CattleService"/> class. Every query here only reads, so it runs
    /// on the read-only context (the cluster's reader endpoint).
    /// </summary>
    /// <param name="dbContext">The read-only context.</param>
    /// <param name="timeProvider">The clock, for the calves' ages.</param>
    public CattleService(CattleReadDbContext dbContext, TimeProvider timeProvider)
        : this((DbContext)dbContext, timeProvider)
    {
    }

    public CattleService(DbContext dbContext, TimeProvider? timeProvider = null)
    {
        this.dbContext = dbContext;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Lists the animals LIS records as being on the holding now (LREG-1061: LIS, not CADS, is the primary record of
    /// where each animal is). An animal that has moved off, or died, has no current holding, so is not listed.
    /// </summary>
    public async Task<IEnumerable<CattleResponse>> GetCattleForHoldingAsync(string cph, CattleFilter? filter = null, CancellationToken cancellationToken = default)
    {
        var storedCph = NormaliseCph(cph);

        var animals = await dbContext.Set<Animal>()
            .AsNoTracking()
            .Include(a => a.Errors)
            .Include(a => a.Breed)
            .Where(a => a.CurrentCph == storedCph)
            .OrderBy(a => a.EarTag)
            .ToListAsync(cancellationToken);

        var cattle = animals.Select(ToCattleResponse);

        return filter is { IsEmpty: false }
            ? cattle.Where(filter.Matches).ToList()
            : cattle.ToList();
    }

    /// <summary>
    /// Gets what LIS records about one animal (LREG-1061: LIS, not CADS, is the primary record). Its registered and
    /// death locations come from its birth and death journeys; journeys whose side was rejected are ignored.
    /// </summary>
    /// <exception cref="NotFoundException">LIS has no record of the animal.</exception>
    public async Task<CattleDetailsResponse> GetCattleDetailsAsync(string earTag, CancellationToken cancellationToken = default)
    {
        var animal = await dbContext.Set<Animal>()
            .AsNoTracking()
            .Include(a => a.Breed)
            .Include(a => a.Relationships)
            .Include(a => a.SubmissionAnimal)
            .FindByEarTagAsync(earTag, cancellationToken)
            ?? throw new NotFoundException($"Animal '{earTag}' was not found.");

        var journeys = await dbContext.Set<Movement>()
            .AsNoTracking()
            .Where(m => m.AnimalId == animal.Id
                        && (m.Reason == MovementReasons.Birth || m.Reason == MovementReasons.Death)
                        && m.OnCph != null
                        && m.OnStatus != MovementSideStatuses.Rejected)
            .ToListAsync(cancellationToken);

        var birthCph = journeys
            .Where(m => m.Reason == MovementReasons.Birth)
            .OrderBy(m => m.OnDate)
            .Select(m => m.OnCph)
            .FirstOrDefault();
        var deathCph = journeys
            .Where(m => m.Reason == MovementReasons.Death)
            .OrderByDescending(m => m.OnDate)
            .Select(m => m.OnCph)
            .FirstOrDefault();

        // Her calves, whether she is their genetic dam or carried them as a surrogate.
        var calves = await dbContext.Set<Animal>()
            .AsNoTracking()
            .Include(a => a.Relationships)
            .FindCalvesOfDamAsync(animal, includeSurrogate: true, cancellationToken);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        return new CattleDetailsResponse
        {
            EarTag = animal.EarTag,
            Species = Species,
            Sex = Sex.DescriptionOf(animal.SexId),
            DateBirth = animal.DateBirth,
            DateRegistered = DateOnly.FromDateTime(animal.CreatedAt.UtcDateTime),
            DateOnCph = animal.CurrentCph is null ? null : animal.CurrentCphSince,
            CurrentLocation = ToLocation(animal.CurrentCph),
            RegisteredLocation = ToLocation(birthCph),
            DeathLocation = ToLocation(deathCph),
            Breed = animal.Breed?.Code,
            BreedCode = animal.Breed?.Code,
            BreedName = animal.Breed?.Description,
            State = animal.IsDead ? DeadState : AliveState,
            DamType = DamTypeOf(animal),
            GeneticDamEarTag = animal.GeneticDam?.RelatedEarTag,
            SurrogateDamEarTag = animal.SurrogateDam?.RelatedEarTag,
            SireEarTag = animal.Sire?.RelatedEarTag,
            SireName = animal.Sire?.RelatedName,
            Calves = calves.Select(calf => ToCalfResponse(calf, animal, today)).ToList(),
        };
    }

    public async Task<IEnumerable<BundleResponse>> GetBundlesForHoldingAsync(string cph)
    {
        var submissions = await dbContext.Set<Submission>()
            .AsNoTracking()
            .Include(s => s.Animals)
                .ThenInclude(a => a.Errors)
            .Where(s => s.CountyParishHolding == cph)
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync();

        return submissions.Select(s => new BundleResponse
        {
            Id = s.Reference,
            ClientReference = s.ClientReference,
            CountyParishHolding = s.CountyParishHolding,
            SubmittedBy = s.SubmittedBy,
            Status = s.Status,
            CreatedAt = s.CreatedAt,
            Animals = s.Animals.Select(a => new BundleAnimalResponse
            {
                Id = a.Id,
                SubmissionId = s.Reference,
                Status = a.Status,
                EarTag = a.EarTag,
                DateBirth = a.DateBirth,
                Sex = a.Sex,
                Breed = a.Breed,
                DamType = a.DamType,
                DamGeneticEarTag = a.DamGeneticEarTag,
                DamSurrogateEarTag = a.DamSurrogateEarTag,
                SireEarTag = a.SireEarTag,
                SireName = a.SireName,
                Errors = a.Errors.Select(e => new BundleAnimalErrorResponse
                {
                    Id = e.Id,
                    AnimalId = e.AnimalId,
                    ErrorCode = e.ErrorCode,
                    ErrorText = e.ErrorText,
                    CreatedAt = e.CreatedAt,
                }).ToList(),
            }).ToList(),
        }).ToList();
    }

    /// <summary>
    /// Holdings are stored as NN/NNN/NNNN. The single-segment route can't carry slashes unencoded, so a CPH given
    /// with other separators, or none, is put into the stored form; anything else is matched as given.
    /// </summary>
    private static string NormaliseCph(string cph)
    {
        var digits = new string(cph.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 9 && cph.Trim().All(c => char.IsAsciiDigit(c) || c is '/' or '-' or ' ')
            ? $"{digits[..2]}/{digits[2..5]}/{digits[5..]}"
            : cph.Trim();
    }

    /// <summary>
    /// LIS holds a location only as its CPH; the holding's name and premises type are KRDS data.
    /// </summary>
    private static CattleLocationResponse? ToLocation(string? cph) =>
        cph is null ? null : new CattleLocationResponse { Identifier = cph, FullIdentifier = cph };

    /// <summary>
    /// The dam type given at registration (kept on the submission animal, as received), lower-cased; when none was
    /// given, it is worked out from the dams recorded, as the CADS response did: surrogate if a surrogate dam is
    /// present, otherwise genetic if a genetic dam is.
    /// </summary>
    private static string? DamTypeOf(Animal animal)
    {
        if (!string.IsNullOrWhiteSpace(animal.SubmissionAnimal?.DamType))
        {
            return animal.SubmissionAnimal.DamType.Trim().ToLowerInvariant();
        }

        if (animal.SurrogateDam is not null)
        {
            return SurrogateDamType;
        }

        return animal.GeneticDam is null ? null : GeneticDamType;
    }

    /// <summary>
    /// A calf of the dam, as listed in her calving history. She is its genetic dam unless she is recorded only as its
    /// surrogate.
    /// </summary>
    private static CattleCalfResponse ToCalfResponse(Animal calf, Animal dam, DateOnly today) => new()
    {
        EarTag = calf.EarTag,
        DateBirth = calf.DateBirth,
        AgeInMonths = calf.DateBirth is { } born ? WholeMonthsBetween(born, calf.DateOfDeath ?? today) : null,
        State = calf.IsDead ? DeadState : AliveState,
        DateDeath = calf.DateOfDeath,
        Sex = Sex.DescriptionOf(calf.SexId),
        Status = AnimalStatus.DescriptionOf(calf.StatusId),
        DamType = IsGeneticDamOf(dam, calf) ? GeneticDamType : SurrogateDamType,
    };

    private static bool IsGeneticDamOf(Animal dam, Animal calf)
    {
        if (calf.GeneticDam is not { } genetic)
        {
            return false;
        }

        return genetic.RelatedAnimalId == dam.Id
            || (genetic.RelatedAnimalId is null && dam.Identities.Any(i => i.EarTag == genetic.RelatedEarTag));
    }

    /// <summary>
    /// Whole months from one date to another: a calf born on 15 March is one month old on 15 April. Never negative.
    /// </summary>
    private static int WholeMonthsBetween(DateOnly from, DateOnly to)
    {
        var months = ((to.Year - from.Year) * 12) + to.Month - from.Month;
        if (to.Day < from.Day)
        {
            months--;
        }

        return Math.Max(months, 0);
    }

    /// <summary>
    /// The breed field keeps the breed code, as before the breed lookup; the breed name is its long description. The
    /// breed filter matches either.
    /// </summary>
    private static CattleResponse ToCattleResponse(Animal animal) => new()
    {
        EarTag = animal.EarTag,
        DateBirth = animal.DateBirth,
        DateOnCph = animal.CurrentCphSince,
        Sex = Sex.DescriptionOf(animal.SexId),
        Breed = animal.Breed?.Code,
        BreedCode = animal.Breed?.Code,
        BreedName = animal.Breed?.Description,
        Status = AnimalStatus.DescriptionOf(animal.StatusId),
        Errors = animal.Errors
            .OrderBy(e => e.CreatedAt)
            .Select(e => new CattleErrorResponse { ErrorCode = e.ErrorCode, ErrorText = e.ErrorText, InvalidValue = e.InvalidValue })
            .ToList(),
    };
}
