// <copyright file="IEarTagService.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Lis.Api.Interfaces;

using Defra.Lis.Api.Models.Responses;

/// <summary>
/// Reads the ear tags issued to holdings and changes their status.
/// </summary>
public interface IEarTagService
{
    /// <summary>The <c>status</c> filter value that selects every tag that can be allocated to an animal (NEW).</summary>
    public const string AvailableFilter = "available";

    /// <summary>Gets the ear tags issued to a holding, ordered by tag.</summary>
    /// <param name="cph">The CPH, for example <c>12/345/6789</c>.</param>
    /// <param name="status">
    /// Optional filter: <c>available</c>, or a status code (NEW, USED, CANCELLED, DEAD). Case-insensitive.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching tags; empty when the holding has none.</returns>
    /// <exception cref="ArgumentException">The status filter is not recognised.</exception>
    Task<IReadOnlyList<EarTagResponse>> GetForHoldingAsync(string cph, string? status, CancellationToken cancellationToken);

    /// <summary>Gets one ear tag.</summary>
    /// <exception cref="Core.Exceptions.NotFoundException">The tag does not exist.</exception>
    Task<EarTagResponse> GetAsync(string tag, CancellationToken cancellationToken);

    /// <summary>Marks a new ear tag as used.</summary>
    /// <exception cref="Core.Exceptions.NotFoundException">The tag does not exist.</exception>
    /// <exception cref="Core.Exceptions.ConflictException">The tag is not new, or was changed at the same time.</exception>
    Task<EarTagResponse> MarkUsedAsync(string tag, string changedBy, CancellationToken cancellationToken);

    /// <summary>Cancels a new ear tag. The tag is kept and can be reinstated.</summary>
    /// <exception cref="Core.Exceptions.NotFoundException">The tag does not exist.</exception>
    /// <exception cref="Core.Exceptions.ConflictException">The tag is not new, or was changed at the same time.</exception>
    Task<EarTagResponse> CancelAsync(string tag, string reason, string changedBy, CancellationToken cancellationToken);

    /// <summary>Reinstates a cancelled ear tag, making it new (available) again.</summary>
    /// <exception cref="Core.Exceptions.NotFoundException">The tag does not exist.</exception>
    /// <exception cref="Core.Exceptions.ConflictException">The tag is not cancelled, or was changed at the same time.</exception>
    Task<EarTagResponse> ReinstateAsync(string tag, string? reason, string changedBy, CancellationToken cancellationToken);

    /// <summary>Records that the animal wearing a used ear tag has died.</summary>
    /// <exception cref="Core.Exceptions.NotFoundException">The tag does not exist.</exception>
    /// <exception cref="Core.Exceptions.ConflictException">The tag is not used, or was changed at the same time.</exception>
    Task<EarTagResponse> RecordDeathAsync(string tag, string? reason, string changedBy, CancellationToken cancellationToken);

    /// <summary>Puts a dead ear tag back in use because its animal has been found alive.</summary>
    /// <exception cref="Core.Exceptions.NotFoundException">The tag does not exist.</exception>
    /// <exception cref="Core.Exceptions.ConflictException">The tag is not dead, or was changed at the same time.</exception>
    Task<EarTagResponse> ResurrectAsync(string tag, string? reason, string changedBy, CancellationToken cancellationToken);
}
