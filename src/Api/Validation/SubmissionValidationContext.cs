// <copyright file="SubmissionValidationContext.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Validation;

using System.Text.RegularExpressions;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Models.Responses;

/// <summary>
/// Everything the per-animal rules need that is computed once per submission:
/// the configured thresholds and patterns, the CADS animals for the holding, the
/// animals already held in other submissions, the ear tags already allocated to an
/// LIS animal record, and the ear tags duplicated in this file.
/// </summary>
internal sealed class SubmissionValidationContext
{
    public SubmissionValidationContext(
        Submission submission,
        SubmissionValidationOptions options,
        IReadOnlyList<CattleResponse> holdingCattle,
        IReadOnlyList<SubmissionAnimal> existingAnimals,
        IReadOnlySet<string> allocatedEarTags,
        DateOnly today)
    {
        Submission = submission;
        Options = options;
        HoldingCattle = holdingCattle;
        ExistingAnimals = existingAnimals;
        AllocatedEarTags = allocatedEarTags;
        Today = today;
        EarTagRegex = new Regex(options.EarTagRegexPattern, RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));

        var cphRegex = new Regex(options.CphRegexPattern, RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));
        IsCphValid = !string.IsNullOrWhiteSpace(submission.CountyParishHolding) && cphRegex.IsMatch(submission.CountyParishHolding);

        DuplicateEarTags = submission.Animals
            .Where(a => !string.IsNullOrWhiteSpace(a.EarTag))
            .GroupBy(a => a.EarTag.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public Submission Submission { get; }

    public SubmissionValidationOptions Options { get; }

    /// <summary>
    /// Gets the animals LIS records as on the submission's holding now.
    /// </summary>
    public IReadOnlyList<CattleResponse> HoldingCattle { get; }

    public IReadOnlyList<SubmissionAnimal> ExistingAnimals { get; }

    /// <summary>
    /// Gets the ear tags, in CTS form, already allocated to an LIS animal record by another submission.
    /// </summary>
    public IReadOnlySet<string> AllocatedEarTags { get; }

    public DateOnly Today { get; }

    public Regex EarTagRegex { get; }

    public bool IsCphValid { get; }

    public HashSet<string> DuplicateEarTags { get; }

    public bool IsValidEarTagFormat(string earTag) => EarTagRegex.IsMatch(earTag);

    /// <summary>
    /// Finds an animal by ear tag among the animals on the holding first, then in animals held by other submissions.
    /// </summary>
    /// <returns></returns>
    public CattleResponse? FindAnimal(string earTag)
    {
        var onHolding = HoldingCattle.FirstOrDefault(c => EarTags.AreEqual(c.EarTag, earTag));
        if (onHolding != null)
        {
            return onHolding;
        }

        return ExistingAnimals
            .Where(a => EarTags.AreEqual(a.EarTag, earTag))
            .Select(a => new CattleResponse { EarTag = a.EarTag, DateBirth = a.DateBirth, Sex = a.Sex })
            .FirstOrDefault();
    }

    /// <summary>
    /// An ear tag is never issued to two animals: it is in use when an animal on the holding has it, another submission completed it,
    /// or it is already allocated to an LIS animal record (LREG-1003).
    /// </summary>
    /// <param name="earTag">The ear tag as submitted.</param>
    /// <returns><see langword="true"/> when the tag is already in use.</returns>
    public bool IsEarTagAlreadyUsed(string earTag)
    {
        return HoldingCattle.Any(c => EarTags.AreEqual(c.EarTag, earTag))
               || ExistingAnimals.Any(a => EarTags.AreEqual(a.EarTag, earTag) && a.Status == Statuses.Complete)
               || (CtsFormat.EarTag(earTag) is { } ctsEarTag && AllocatedEarTags.Contains(ctsEarTag));
    }

    /// <summary>
    /// Birth dates of every other calf (in this submission or already held) recorded against the dam.
    /// </summary>
    /// <returns></returns>
    public IEnumerable<DateOnly> OtherCalfBirthDates(SubmissionAnimal calf, string damEarTag)
    {
        var siblingsInFile = Submission.Animals.Where(a => a.Id != calf.Id);

        return siblingsInFile
            .Concat(ExistingAnimals)
            .Where(a => a.DateBirth.HasValue && EarTags.HasDam(a, damEarTag))
            .Select(a => a.DateBirth!.Value);
    }
}
