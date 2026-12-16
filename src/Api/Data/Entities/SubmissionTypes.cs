// <copyright file="SubmissionTypes.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>The kinds of bundle stored as submissions (LREG-1061).</summary>
public static class SubmissionTypes
{
    /// <summary>A registration (birth) bundle.</summary>
    public const string Registration = "registration";

    /// <summary>A move bundle.</summary>
    public const string Move = "move";
}
