// <copyright file="ILuisTagImporter.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

/// <summary>
/// Imports the tag records of the LUIS export into LIS's ear tags. The host implements it.
/// </summary>
/// <remarks>
/// A message can be delivered more than once and LUIS can reissue a page, so importing the same records again must
/// change nothing. A record that cannot be applied is rejected and logged, and the rest are still imported; throw only
/// for a failure that may clear up, so the message is delivered again.
/// </remarks>
public interface ILuisTagImporter
{
    /// <summary>Imports the records of one message.</summary>
    /// <param name="message">The message.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>What the import did.</returns>
    Task<LuisImportSummary> ImportAsync(ImportLuisTags message, CancellationToken cancellationToken);
}
