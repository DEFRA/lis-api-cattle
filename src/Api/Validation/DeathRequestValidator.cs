// <copyright file="DeathRequestValidator.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Validation;

using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Models.Requests;
using FluentValidation;

/// <summary>
/// Checks the shape of an animal's death in a registration or move bundle before it is queued. Whether the death
/// makes sense for the animal (after its birth, not already dead) is checked when the bundle is processed.
/// </summary>
public class DeathRequestValidator : AbstractValidator<DeathRequest>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DeathRequestValidator"/> class.
    /// </summary>
    public DeathRequestValidator()
    {
        RuleFor(x => x.Cph)
            .Must(CtsFormat.IsCph)
            .WithMessage("The death CPH must be in the form nn/nnn/nnnn.");

        RuleFor(x => x.DateOfDeath)
            .NotEmpty();

        RuleFor(x => x.Reason)
            .NotEmpty();
    }
}
