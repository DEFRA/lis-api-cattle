// <copyright file="CtsProgram.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

/// <summary>
/// How LIS names itself in every CTSWeb request (the <c>ProgramName</c> and <c>ProgramVersion</c> attributes).
/// </summary>
public static class CtsProgram
{
    /// <summary>The <c>ProgramName</c> sent in every request.</summary>
    public const string Name = "LIS Cattle API";

    /// <summary>The <c>ProgramVersion</c> sent in every request.</summary>
    public const string Version = "1.0";
}
