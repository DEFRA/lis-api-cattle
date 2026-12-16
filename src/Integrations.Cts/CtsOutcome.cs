// <copyright file="CtsOutcome.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

/// <summary>
/// What CTS has said about some of the animals LIS sent for one submission.
/// </summary>
/// <param name="SubmissionId">The LIS submission.</param>
/// <param name="Kind">What was sent (see <see cref="CtsRequestKinds"/>).</param>
/// <param name="Rows">One entry per animal CTS has said something about.</param>
public sealed record CtsOutcome(Guid SubmissionId, string Kind, IReadOnlyList<CtsRowOutcome> Rows);
