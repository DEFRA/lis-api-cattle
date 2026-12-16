// <copyright file="EarTagStatusChangeRequestValidator.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Validation;

using Defra.Livestock.Api.Models.Requests;
using FluentValidation;

/// <summary>
/// Validates the body of an ear tag status change. Whether a reason is required depends on the change, so that
/// rule is enforced by the ear tag itself.
/// </summary>
public class EarTagStatusChangeRequestValidator : AbstractValidator<EarTagStatusChangeRequest>
{
    /// <summary>The longest accepted <see cref="EarTagStatusChangeRequest.ChangedBy"/>.</summary>
    public const int MaxChangedByLength = 256;

    /// <summary>The longest accepted <see cref="EarTagStatusChangeRequest.Reason"/>.</summary>
    public const int MaxReasonLength = 1000;

    /// <summary>
    /// Initializes a new instance of the <see cref="EarTagStatusChangeRequestValidator"/> class.
    /// </summary>
    public EarTagStatusChangeRequestValidator()
    {
        RuleFor(x => x.ChangedBy)
            .NotEmpty()
            .WithMessage("ChangedBy is required.")
            .MaximumLength(MaxChangedByLength);

        RuleFor(x => x.Reason)
            .MaximumLength(MaxReasonLength);
    }
}
