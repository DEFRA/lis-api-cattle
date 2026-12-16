// <copyright file="RegistrationBundleOutcome.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Registration;

/// <summary>
/// What happened to a queued registration bundle.
/// </summary>
public enum RegistrationBundleOutcome
{
    /// <summary>The bundle and its animals were stored.</summary>
    Stored,

    /// <summary>The bundle was already stored (a redelivered message), so nothing was done.</summary>
    AlreadyStored,
}
