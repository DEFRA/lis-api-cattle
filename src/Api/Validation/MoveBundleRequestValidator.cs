// <copyright file="MoveBundleRequestValidator.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Validation;

using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Models.Requests;
using FluentValidation;

/// <summary>
/// Checks the shape of a move bundle before it is queued. Business rules (the animal exists, is alive and is on the
/// holding) are applied when the bundle is processed, under a lock on the animals (LREG-1061).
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

    /// <summary>The reason for an ordinary move between holdings (the default).</summary>
    public const string MoveReason = "move";

    /// <summary>The reason for a move off the holding to a slaughterhouse or knackers yard.</summary>
    public const string DeathReason = "death";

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

        RuleFor(x => x.Reason)
            .Must(BeAReason)
            .WithMessage($"The reason must be '{MoveReason}' or '{DeathReason}'.");

        RuleFor(x => x.Direction)
            .Must(direction => string.Equals(direction, OffDirection, StringComparison.OrdinalIgnoreCase))
            .WithMessage($"A '{DeathReason}' move must be an '{OffDirection}' move.")
            .When(x => IsDeath(x.Reason));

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

                animal.RuleFor(a => a.Death!)
                    .SetValidator(new DeathRequestValidator())
                    .When(a => a.Death != null);
            });

        RuleForEach(x => x.Animals)
            .Must(animal => animal?.Death != null)
            .WithMessage($"Each animal in a '{DeathReason}' bundle must say where, when and why it died.")
            .When(x => IsDeath(x.Reason));

        RuleForEach(x => x.Animals)
            .Must(animal => animal?.Death == null)
            .WithMessage($"Only an animal in a '{DeathReason}' bundle can have a death.")
            .When(x => !IsDeath(x.Reason));
    }

    /// <summary>Whether the bundle's reason is a death.</summary>
    /// <param name="reason">The bundle's reason.</param>
    /// <returns><see langword="true"/> for a death bundle.</returns>
    public static bool IsDeath(string? reason) => string.Equals(reason?.Trim(), DeathReason, StringComparison.OrdinalIgnoreCase);

    private static bool BeADirection(string? direction) =>
        string.Equals(direction, OnDirection, StringComparison.OrdinalIgnoreCase)
        || string.Equals(direction, OffDirection, StringComparison.OrdinalIgnoreCase);

    private static bool BeAReason(string? reason) =>
        string.IsNullOrWhiteSpace(reason)
        || string.Equals(reason.Trim(), MoveReason, StringComparison.OrdinalIgnoreCase)
        || IsDeath(reason);

    private static bool BeAnEarTag(string? earTag) =>
        CtsFormat.EarTag(earTag) is { Length: <= CtsFormat.MaxEarTagLength };
}
