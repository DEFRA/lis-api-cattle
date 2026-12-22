// <copyright file="PostgresLuisPollLock.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

using Defra.Livestock.Sdk.Storage.Postgres;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

/// <summary>
/// The LUIS download lock as a Postgres session advisory lock, held on its own connection for the whole download. If
/// the instance dies, its connection closes and Postgres releases the lock.
/// </summary>
public sealed class PostgresLuisPollLock([FromKeyedServices(PostgresConnectionType.ReadWrite)] NpgsqlDataSource dataSource)
    : ILuisPollLock
{
    /// <summary>The advisory lock key: "LUIS" in ASCII.</summary>
    public const long LockKey = 0x4C554953;

    /// <inheritdoc />
    public async Task<IAsyncDisposable?> TryAcquireAsync(CancellationToken cancellationToken)
    {
        var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var command = new NpgsqlCommand("select pg_try_advisory_lock(@key)", connection);
            command.Parameters.AddWithValue("key", LockKey);

            if (await command.ExecuteScalarAsync(cancellationToken) is true)
            {
                return new Held(connection);
            }
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }

        await connection.DisposeAsync();
        return null;
    }

    private sealed class Held(NpgsqlConnection connection) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await using var command = new NpgsqlCommand("select pg_advisory_unlock(@key)", connection);
                command.Parameters.AddWithValue("key", LockKey);
                await command.ExecuteScalarAsync();
            }
            finally
            {
                // Closing the session releases the lock too, should the unlock fail.
                await connection.DisposeAsync();
            }
        }
    }
}
