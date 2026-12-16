// <copyright file="CattleDbContext.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data;

using Defra.Livestock.Api.Data.Mappings;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// The read-write context, on the cluster's writer endpoint.
/// </summary>
public sealed class CattleDbContext(DbContextOptions<CattleDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyCattleMappings();
    }
}
