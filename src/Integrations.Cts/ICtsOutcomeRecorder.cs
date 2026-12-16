// <copyright file="ICtsOutcomeRecorder.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

/// <summary>
/// Records what CTS said on LIS's own records. The host implements it: CTS only fills in the CTS status of what LIS
/// recorded, and never changes LIS's own state.
/// </summary>
/// <remarks>
/// It may be called more than once with the same outcome, and with a <see cref="CtsRowStatuses.Sent"/> row after the
/// row's final status, so it must not undo a final status.
/// </remarks>
public interface ICtsOutcomeRecorder
{
    /// <summary>Records the outcome.</summary>
    /// <param name="outcome">What CTS said.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the outcome is saved.</returns>
    Task RecordAsync(CtsOutcome outcome, CancellationToken cancellationToken);
}
