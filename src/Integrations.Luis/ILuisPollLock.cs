// <copyright file="ILuisPollLock.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

/// <summary>
/// Makes sure only one instance downloads the LUIS export at a time, so the pages are queued in the order LUIS
/// served them.
/// </summary>
public interface ILuisPollLock
{
    /// <summary>Takes the lock if no other instance holds it.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The lock, released when disposed; <see langword="null"/> when another instance holds it.</returns>
    Task<IAsyncDisposable?> TryAcquireAsync(CancellationToken cancellationToken);
}
