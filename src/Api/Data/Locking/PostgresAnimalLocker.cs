// <copyright file="PostgresAnimalLocker.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Locking;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

public sealed class PostgresAnimalLocker : IAnimalLocker
{
    public async Task<IAnimalLock> LockAsync(DbContext dbContext, IReadOnlyCollection<string> earTags, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(earTags);

        var tags = earTags.ToArray();
        var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            // The animals are found by any of their tags (cattle.animal_identity), and locked in ID order. FOR UPDATE
            // (without SKIP LOCKED) waits for another instance's lock, then sees what it committed.
            await dbContext.Database
                .SqlQuery<long>($"""
                    SELECT a.id AS "Value"
                    FROM cattle.animal a
                    WHERE a.id IN (SELECT i.animal_id FROM cattle.animal_identity i WHERE i.ear_tag = ANY({tags}))
                    ORDER BY a.id
                    FOR UPDATE OF a
                    """)
                .ToListAsync(cancellationToken);

            return new Lock(transaction);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private sealed class Lock(IDbContextTransaction transaction) : IAnimalLock
    {
        public Task CommitAsync(CancellationToken cancellationToken = default) =>
            transaction.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
