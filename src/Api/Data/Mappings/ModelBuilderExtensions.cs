// <copyright file="ModelBuilderExtensions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Mappings;

using Microsoft.EntityFrameworkCore;

public static class ModelBuilderExtensions
{
    /// <summary>
    /// Applies the cattle entity mappings: every <see cref="IEntityTypeConfiguration{TEntity}"/> in this namespace.
    /// </summary>
    /// <param name="modelBuilder">The model builder.</param>
    /// <returns>The model builder, for chaining.</returns>
    public static ModelBuilder ApplyCattleMappings(this ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(SubmissionConfiguration).Assembly,
            type => type.Namespace == typeof(SubmissionConfiguration).Namespace);
}
