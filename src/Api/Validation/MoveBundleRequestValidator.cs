// <copyright file="MoveBundleRequestValidator.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Lis.Api.Validation;

using Defra.Lis.Api.Cts;
using Defra.Lis.Api.Models.Requests;
using FluentValidation;

/// <summary>
/// Checks the shape of a move bundle before it is queued. Business rules (the animal is on the holding, the move
/// date is allowed) are left to the downstream processing.
/// </summary>
public class MoveBundleRequestValidator : AbstractValidator<MoveBundleRequest>
{
    /// <summary>The most animals one bundle can hold, which keeps the SQS message well under its size limit.</summary>
    public const int MaxAnimalsPerBundle = 1000;

    /// <summary>The longest client reference accepted.</summary>
    public const int MaxClientReferenceLength = 100;

    /// <summary>The direction of a move on to the holding.</summary>
    public const string OnDirection = "on";

    /// <summary>The direction of a move off the holding.</summary>
    public const string OffDirection = "off";

    /// <summary>
    /// Initializes a new instance of the <see cref="MoveBundleRequestValidator"/> class.
    /// </summary>
    public MoveBundleRequestValidator()
    {
        RuleFor(x => x.ClientReference)
            .NotEmpty()
            .MaximumLength(MaxClientReferenceLength);

        RuleFor(x => x.SubmittedBy)
            .NotEmpty();

        RuleFor(x => x.Holding)
            .NotNull();

        RuleFor(x => x.Holding.Cph)
            .Must(CtsFormat.IsCph)
            .WithMessage("The holding CPH must be in the form nn/nnn/nnnn.")
            .When(x => x.Holding != null);

        RuleFor(x => x.Direction)
            .Must(BeADirection)
            .WithMessage($"The direction must be '{OnDirection}' or '{OffDirection}'.");

        RuleFor(x => x.Animals)
            .NotEmpty()
            .WithMessage("A move bundle must contain at least one animal.")
            .Must(animals => animals.Count <= MaxAnimalsPerBundle)
            .WithMessage($"A move bundle cannot contain more than {MaxAnimalsPerBundle} animals.");

        RuleForEach(x => x.Animals)
            .NotNull()
            .ChildRules(animal =>
            {
                animal.RuleFor(a => a.EarTag)
                    .Must(BeAnEarTag)
                    .WithMessage($"The ear tag is required and cannot be longer than {CtsFormat.MaxEarTagLength} characters in CTS form.");

                animal.RuleFor(a => a.DateOfMove)
                    .NotEmpty();
            });
    }

    private static bool BeADirection(string? direction) =>
        string.Equals(direction, OnDirection, StringComparison.OrdinalIgnoreCase)
        || string.Equals(direction, OffDirection, StringComparison.OrdinalIgnoreCase);

    private static bool BeAnEarTag(string? earTag) =>
        CtsFormat.EarTag(earTag) is { Length: <= CtsFormat.MaxEarTagLength };
}
