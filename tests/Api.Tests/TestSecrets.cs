// <copyright file="TestSecrets.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using System.Security.Cryptography;

/// <summary>
/// Random, password-like values for test credentials (passwords, client secrets, API keys), so no credential is
/// written into the test source. Each call returns a new value: keep it in a field when a test must compare it.
/// </summary>
/// <remarks>
/// The characters are letters, digits and a few symbols that need no escaping in a connection string, XML, JSON,
/// a URL or an HTTP header, so a value can go anywhere a test puts a credential.
/// </remarks>
internal static class TestSecrets
{
    /// <summary>The longest password the CTS schema accepts for a CTS Online user.</summary>
    public const int CtsOnlinePasswordMaxLength = 15;

    private const string Characters = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789-_.!*";

    public static string Create(int length = 24) => RandomNumberGenerator.GetString(Characters, length);
}
