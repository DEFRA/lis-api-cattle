// <copyright file="Breed.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// A cattle breed (<c>cattle.breed</c>), loaded from the CTS breed table. Read-only: the rows come from the changelog.
/// </summary>
public class Breed
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Breed"/> class. The changelog loads the breeds; this is for tests.
    /// </summary>
    /// <param name="id">The ID (CTS's BRD_ID).</param>
    /// <param name="code">The CTS breed code.</param>
    /// <param name="description">The breed's name.</param>
    /// <param name="isDairy">Whether CTS types it a dairy breed.</param>
    /// <param name="isAvailable">Whether the breed is in use, rather than replaced by another code.</param>
    public Breed(int id, string code, string description, bool isDairy = false, bool isAvailable = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        Id = id;
        Code = code;
        Description = description;
        IsDairy = isDairy;
        IsAvailable = isAvailable;
    }

    /// <summary>Gets the ID, which is CTS's BRD_ID.</summary>
    public int Id { get; }

    /// <summary>Gets the CTS breed code (one to five capital letters) that bundles and CTS use.</summary>
    public string Code { get; }

    /// <summary>Gets the breed's name.</summary>
    public string Description { get; }

    /// <summary>Gets a value indicating whether CTS types it a dairy breed (BRD_TYPE D).</summary>
    public bool IsDairy { get; }

    /// <summary>Gets a value indicating whether the breed is in use (CTS status 1) rather than replaced by another code (2).</summary>
    public bool IsAvailable { get; }
}
