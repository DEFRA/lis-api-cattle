// <copyright file="IAnimalLocker.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Locking;

using Microsoft.EntityFrameworkCore;

public interface IAnimalLocker
{
    /// <summary>
    /// Locks the animal rows known by the given ear tags (any of their tags, through <c>cattle.animal_identity</c>) inside a transaction on <paramref name="dbContext"/>, waiting
    /// for any other instance that holds one of them, so that only one bundle at a time changes an animal's
    /// location and movements (LREG-1061). Ear tags with no animal are ignored.
    /// </summary>
    /// <remarks>
    /// The rows are locked in ID order, so two bundles naming the same animals cannot deadlock. The transaction
    /// is opened here, so a context with a retrying execution strategy must call this, and do all the work under the
    /// lock, inside <c>dbContext.Database.CreateExecutionStrategy().ExecuteAsync</c>.
    /// </remarks>
    /// <param name="dbContext">The context whose transaction holds the lock.</param>
    /// <param name="earTags">The animals' ear tags, in CTS form.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    Task<IAnimalLock> LockAsync(DbContext dbContext, IReadOnlyCollection<string> earTags, CancellationToken cancellationToken = default);
}
