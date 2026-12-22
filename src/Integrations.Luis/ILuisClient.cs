// <copyright file="ILuisClient.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

using Defra.Livestock.Integrations.Luis.Export;

/// <summary>
/// Calls the LUIS identification API. One instance holds one token, so use one instance for one download.
/// </summary>
public interface ILuisClient
{
    /// <summary>
    /// Downloads the next page of the ear tag export. The page is consumed by downloading it, so queue it before
    /// asking for the next one.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The page; an empty page with nothing further when LUIS has nothing to export.</returns>
    /// <remarks>LUIS answers 200 with an empty page when there is nothing to export; any error status throws.</remarks>
    /// <exception cref="LuisRequestException">LUIS refused the call, failed, or could not be reached.</exception>
    Task<LuisExportResponse> ExportAsync(CancellationToken cancellationToken);
}
