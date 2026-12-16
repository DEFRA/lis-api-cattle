// <copyright file="MoveBundleBackgroundService.logger.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

public partial class MoveBundleBackgroundService
{
    [LoggerMessage(LogLevel.Information, "Move bundle consumer started")]
    partial void LogMoveBundleConsumerStarted();

    [LoggerMessage(LogLevel.Information, "Move bundle consumer stopped")]
    partial void LogMoveBundleConsumerStopped();

    [LoggerMessage(LogLevel.Error, "Unhandled error in the move bundle consumer")]
    partial void LogUnhandledErrorInMoveBundleConsumer(Exception exception);
}
