// <copyright file="PostgresFixture.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using Defra.Livestock.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

/// <summary>
/// A throwaway Postgres with the service's Liquibase schema applied. Needs Docker, so tests that use it carry
/// <c>Category=Integration</c> and are filtered out of the Docker image build.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private static readonly string[] ChangelogFiles = ["schema/01/00-roles.sql", "schema/01/01-eartag.sql", "schema/01/02-intake.sql", "schema/01/03-cattle.sql", "schema/01/04-movement.sql", "schema/01/05-cts.sql"];

    private readonly PostgreSqlContainer container = new PostgreSqlBuilder("postgres:16-alpine").Build();

    public string ConnectionString => container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await container.StartAsync();

        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();

        // The changelog hands the tables to the DDL role that CDP creates.
        await using (var role = new NpgsqlCommand("CREATE ROLE lis_api_cattle_ddl", connection))
        {
            await role.ExecuteNonQueryAsync();
        }

        // The schema, then the preload data (one file per table), as the changelog runs them.
        var data = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "changelog", "data"), "*.sql").Order(StringComparer.Ordinal);
        foreach (var file in ChangelogFiles.Select(f => Path.Combine(AppContext.BaseDirectory, "changelog", f)).Concat(data))
        {
            var sql = await File.ReadAllTextAsync(file);
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }
    }

    public ValueTask DisposeAsync() => container.DisposeAsync();

    public CattleDbContext CreateDbContext() => CreateDbContext(ConnectionString);

    /// <summary>
    /// A context that retries transient failures, as the SDK registration does in the deployed service.
    /// </summary>
    /// <returns></returns>
    public CattleDbContext CreateRetryingDbContext() => new(
        new DbContextOptionsBuilder<CattleDbContext>()
            .UseNpgsql(ConnectionString, npgsql => npgsql.EnableRetryOnFailure())
            .Options);

    /// <summary>
    /// A context on the template1 database, which has none of the service's tables.
    /// </summary>
    /// <returns></returns>
    public CattleDbContext CreateDbContextWithoutSchema() => CreateDbContext(
        new NpgsqlConnectionStringBuilder(ConnectionString) { Database = "template1" }.ConnectionString);

    private static CattleDbContext CreateDbContext(string connectionString) => new(
        new DbContextOptionsBuilder<CattleDbContext>().UseNpgsql(connectionString).Options);
}
