// <copyright file="AnimalStatuses.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>The states of an animal record (LREG-1003).</summary>
public static class AnimalStatuses
{
    /// <summary>The registration was received and CTS has not given its outcome yet.</summary>
    public const string Pending = "pending";

    /// <summary>CTS accepted the registration.</summary>
    public const string Registered = "registered";

    /// <summary>CTS rejected the registration; the errors are recorded against the animal.</summary>
    public const string Error = "error";

    /// <summary>
    /// The animal has died (LREG-1061). It is set when a death move off the owner's holding is reported, and it
    /// drives the ear tag to dead. A dead animal cannot take part in another move.
    /// </summary>
    public const string Dead = "dead";
}
