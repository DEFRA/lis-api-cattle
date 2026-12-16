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
            // FOR UPDATE (without SKIP LOCKED) waits for another instance's lock, then sees what it committed.
            await dbContext.Database
                .SqlQuery<Guid>($"""
                    SELECT id AS "Value"
                    FROM public.animals
                    WHERE ear_tag = ANY({tags})
                    ORDER BY ear_tag
                    FOR UPDATE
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
