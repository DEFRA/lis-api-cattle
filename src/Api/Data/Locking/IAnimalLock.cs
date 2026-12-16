// <copyright file="IAnimalLock.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Locking;

public interface IAnimalLock : IAsyncDisposable
{
    /// <summary>
    /// Commits the changes saved under the lock and releases the animal rows.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    Task CommitAsync(CancellationToken cancellationToken = default);
}
