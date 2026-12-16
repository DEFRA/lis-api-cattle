// <copyright file="CattleReadDbContext.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data;

using Defra.Livestock.Api.Data.Mappings;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// The read-only context, on the cluster's reader endpoint. It does not track entities, so it is for queries only.
/// </summary>
public sealed class CattleReadDbContext(DbContextOptions<CattleReadDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyCattleMappings();
    }
}
