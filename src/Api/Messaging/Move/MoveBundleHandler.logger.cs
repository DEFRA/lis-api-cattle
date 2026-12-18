// <copyright file="MoveBundleHandler.logger.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

using Defra.Livestock.Api.Data.Entities;

public partial class MoveBundleHandler
{
    [LoggerMessage(LogLevel.Information, "Applied move bundle {SubmissionId} (client reference {ClientReference}) to LIS: {AcceptedCount} animals accepted, {RejectedCount} rejected, {DiedCount} recorded as dead")]
    partial void LogBundleApplied(Guid submissionId, string clientReference, int acceptedCount, int rejectedCount, int diedCount);

    [LoggerMessage(LogLevel.Information, "Move bundle {SubmissionId} was already applied, so it is not applied again")]
    partial void LogBundleAlreadyApplied(Guid submissionId);

    [LoggerMessage(LogLevel.Warning, "Ear tag {EarTag} of an animal recorded as dead is {Status}, not used, so it was left as it is")]
    partial void LogEarTagNotMadeDead(string earTag, EarTagStatus status);
}
