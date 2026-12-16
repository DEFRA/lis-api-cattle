// <copyright file="ICadsDeltaSource.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cads.Delta;

/// <summary>
/// The CADS delta of changes: what changed in CADS since a point LIS last read up to. A skeleton only. The CADS
/// contract, what LIS does with each change, and how often it reads are not yet decided, so nothing implements or
/// calls this yet.
/// </summary>
public interface ICadsDeltaSource
{
    /// <summary>
    /// Reads the next page of changes after <paramref name="cursor"/>.
    /// </summary>
    /// <param name="cursor">Where the last page ended, or <see langword="null"/> to start from the beginning.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>The changes, and the cursor to resume from.</returns>
    Task<CadsDeltaPage> GetChangesAsync(string? cursor, CancellationToken cancellationToken = default);
}
