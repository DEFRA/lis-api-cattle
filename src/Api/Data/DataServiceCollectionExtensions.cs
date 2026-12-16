// <copyright file="DataServiceCollectionExtensions.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data;

using Defra.Livestock.Api.Data.Locking;
using Defra.Livestock.Sdk.Storage.Postgres;
using Microsoft.Extensions.DependencyInjection;

public static class DataServiceCollectionExtensions
{
    public static IServiceCollection AddCattleDatabaseConfigurations(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddPostgres(configuration)
            .AddPostgresDbContext<CattleDbContext>(PostgresConnectionType.ReadWrite)
            .AddPostgresDbContext<CattleReadDbContext>(PostgresConnectionType.ReadOnly);

        services.AddSingleton<ISubmissionBatchClaimer, PostgresSubmissionBatchClaimer>();
        services.AddSingleton<ISubmissionLocker, PostgresSubmissionLocker>();
        services.AddSingleton<IAnimalLocker, PostgresAnimalLocker>();

        return services;
    }
}
