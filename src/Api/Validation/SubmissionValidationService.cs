// <copyright file="SubmissionValidationService.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Validation;

using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Interfaces;
using Defra.Livestock.Api.Models.Responses;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

public partial class SubmissionValidationService(
    DbContext dbContext,
    ICattleService cattleService,
    IOptions<SubmissionValidationOptions> options,
    ILogger<SubmissionValidationService> logger)
    : ISubmissionValidationService
{
    private readonly SubmissionValidationOptions options = options.Value;

    public SubmissionValidationService(
        CattleDbContext dbContext,
        ICattleService cattleService,
        IOptions<SubmissionValidationOptions> options,
        ILogger<SubmissionValidationService> logger)
        : this((DbContext)dbContext, cattleService, options, logger)
    {
    }

    public async Task<SubmissionValidationResult> ValidateSubmissionByIdAsync(Guid submissionId, CancellationToken cancellationToken = default)
    {
        var submission = await dbContext.Set<Submission>()
            .Include(s => s.Animals)
                .ThenInclude(a => a.Errors)
            .FirstOrDefaultAsync(s => s.Id == submissionId, cancellationToken);

        if (submission == null)
        {
            LogSubmissionWithIdSubmissionidNotFoundForValidation(submissionId);
            throw new KeyNotFoundException($"Submission with ID {submissionId} not found.");
        }

        var result = await ValidateSubmissionAsync(submission, cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);

        return result;
    }

    public async Task<SubmissionValidationResult> ValidateSubmissionAsync(Submission submission, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(submission);

        LogStartingValidationForSubmissionSubmissionidCphCph(submission.Id, submission.CountyParishHolding);

        var context = await BuildContextAsync(submission, cancellationToken);

        var result = new SubmissionValidationResult
        {
            SubmissionId = submission.Id,
        };

        foreach (var animal in submission.Animals)
        {
            var errors = SubmissionAnimalRules.Validate(animal, context);
            ApplyErrors(animal, errors);

            result.AnimalResults.Add(new SubmissionAnimalValidationResult
            {
                AnimalId = animal.Id,
                EarTag = animal.EarTag,
                IsValid = errors.Count == 0,
                Errors = errors,
            });
        }

        submission.RefreshStatusFromAnimals();

        result.IsValid = result.AnimalResults.All(a => a.IsValid);
        result.Status = submission.Status;
        result.ErrorCount = result.AnimalResults.Sum(a => a.Errors.Count);

        LogValidationCompletedForSubmissionSubmissionidStatusStatusErrorsErrorcount(submission.Id, submission.Status, result.ErrorCount);

        return result;
    }

    private static void ApplyErrors(SubmissionAnimal animal, List<ValidationErrorItem> errors)
    {
        animal.ClearErrors();

        if (errors.Count == 0)
        {
            animal.UpdateStatus(Statuses.Complete);
            return;
        }

        foreach (var error in errors)
        {
            animal.AddError(error.Code, error.Description);
        }

        animal.UpdateStatus(Statuses.Error);
    }

    private async Task<SubmissionValidationContext> BuildContextAsync(Submission submission, CancellationToken cancellationToken)
    {
        // The animals LIS records as on the holding now: already used tags and dam details (LIS, not CADS, is the
        // primary record).
        IReadOnlyList<CattleResponse> holdingCattle = string.IsNullOrWhiteSpace(submission.CountyParishHolding)
            ? []
            : [.. await cattleService.GetCattleForHoldingAsync(submission.CountyParishHolding, cancellationToken: cancellationToken)];

        // Animals held by other submissions: already used tags, dam details and earlier calvings.
        var existingAnimals = await dbContext.Set<SubmissionAnimal>()
            .AsNoTracking()
            .Where(a => a.SubmissionId != submission.Id)
            .ToListAsync(cancellationToken);

        // Ear tags already allocated to an LIS animal record by another submission: a tag is never reused.
        var earTags = submission.Animals
            .Select(a => CtsFormat.EarTag(a.EarTag))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var allocatedEarTags = (await dbContext.Set<Animal>()
                .AsNoTracking()
                .Where(a => a.SubmissionId != submission.Id && earTags.Contains(a.EarTag))
                .Select(a => a.EarTag)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);

        return new SubmissionValidationContext(
            submission,
            options,
            holdingCattle,
            existingAnimals,
            allocatedEarTags,
            DateOnly.FromDateTime(DateTime.UtcNow));
    }
}
