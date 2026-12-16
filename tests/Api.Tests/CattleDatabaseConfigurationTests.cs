// <copyright file="CattleDatabaseConfigurationTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Data.Locking;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

public class CattleDatabaseConfigurationTests
{
    // PostgresOptions is internal to the SDK, so these tests read its configuration section directly.
    private const string PostgresSection = "Postgres";
    private const string LocalConnectionString = "Host=localhost;Port=5432;Database=lis_api_cattle;Username=test;Password=test";

    [Fact]
    public void AppSettings_PostgresSection_HasCdpPlaceholders()
    {
        // Arrange
        var configuration = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json")
            .Build();

        // Act
        var section = configuration.GetSection(PostgresSection);

        // Assert
        Assert.True(section.GetValue<bool>("UseIamAuthentication"));
        Assert.Equal("set in cdp settings", section["ReadWriteConnectionString"]);
        Assert.Equal("set in cdp settings", section["ReadOnlyConnectionString"]);
        Assert.Equal("eu-west-2", section["AwsRegion"]);
    }

    [Fact]
    public void AppSettingsDevelopment_PostgresSection_DisablesIamAuth()
    {
        // Arrange
        var configuration = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json")
            .Build();

        // Act
        var section = configuration.GetSection(PostgresSection);

        // Assert
        Assert.False(section.GetValue<bool>("UseIamAuthentication"));
        Assert.False(string.IsNullOrWhiteSpace(section["ReadWriteConnectionString"]));
    }

    [Fact]
    public void CattleDbContext_Model_IncludesSubmissionEntities()
    {
        // Arrange
        using var context = new CattleDbContext(
            new DbContextOptionsBuilder<CattleDbContext>().UseInMemoryDatabase("TestDb_" + Guid.NewGuid()).Options);

        // Act
        var model = context.Model;
        var submissionType = model.FindEntityType(typeof(Submission));
        var animalType = model.FindEntityType(typeof(SubmissionAnimal));
        var errorType = model.FindEntityType(typeof(SubmissionAnimalError));

        // Assert
        Assert.NotNull(submissionType);
        Assert.Equal("submissions", submissionType.GetTableName());
        Assert.Equal("public", submissionType.GetSchema());

        Assert.NotNull(animalType);
        Assert.Equal("submission_animals", animalType.GetTableName());
        Assert.Equal("public", animalType.GetSchema());

        Assert.NotNull(errorType);
        Assert.Equal("submission_animal_errors", errorType.GetTableName());
        Assert.Equal("public", errorType.GetSchema());
        Assert.Equal("id", errorType.FindProperty(nameof(SubmissionAnimalError.Id))?.GetColumnName());
        Assert.Equal("animal_id", errorType.FindProperty(nameof(SubmissionAnimalError.AnimalId))?.GetColumnName());
        Assert.Equal("error_code", errorType.FindProperty(nameof(SubmissionAnimalError.ErrorCode))?.GetColumnName());
        Assert.Equal("error_text", errorType.FindProperty(nameof(SubmissionAnimalError.ErrorText))?.GetColumnName());
        Assert.Equal("created_at", errorType.FindProperty(nameof(SubmissionAnimalError.CreatedAt))?.GetColumnName());
        Assert.Null(errorType.FindProperty("CreatedById"));
        Assert.Null(errorType.FindProperty("DeletedAt"));

        // Verifies Set<Submission> does not throw InvalidOperationException
        Assert.NotNull(context.Set<Submission>());
    }

    [Fact]
    public void CattleReadDbContext_Model_MatchesCattleDbContext()
    {
        // Arrange
        using var readContext = new CattleReadDbContext(
            new DbContextOptionsBuilder<CattleReadDbContext>().UseInMemoryDatabase("TestDb_" + Guid.NewGuid()).Options);
        using var writeContext = new CattleDbContext(
            new DbContextOptionsBuilder<CattleDbContext>().UseInMemoryDatabase("TestDb_" + Guid.NewGuid()).Options);

        // Act
        var readEntities = readContext.Model.GetEntityTypes().Select(e => e.ClrType).OrderBy(t => t.FullName);
        var writeEntities = writeContext.Model.GetEntityTypes().Select(e => e.ClrType).OrderBy(t => t.FullName);

        // Assert
        Assert.NotEmpty(readEntities);
        Assert.Equal(writeEntities, readEntities);
    }

    [Fact]
    public void AddCattleDatabaseConfigurations_RegistersBothContextsWithTheCattleModel()
    {
        // Arrange
        using var serviceProvider = BuildCattleDatabaseServices();
        using var scope = serviceProvider.CreateScope();

        // Act
        var writeContext = scope.ServiceProvider.GetRequiredService<CattleDbContext>();
        var readContext = scope.ServiceProvider.GetRequiredService<CattleReadDbContext>();

        // Assert
        Assert.NotNull(writeContext.Model.FindEntityType(typeof(Submission)));
        Assert.NotNull(readContext.Model.FindEntityType(typeof(Submission)));
    }

    [Fact]
    public void AddCattleDatabaseConfigurations_ReadContext_DoesNotTrackEntities()
    {
        // Arrange
        using var serviceProvider = BuildCattleDatabaseServices();
        using var scope = serviceProvider.CreateScope();

        // Act
        var writeContext = scope.ServiceProvider.GetRequiredService<CattleDbContext>();
        var readContext = scope.ServiceProvider.GetRequiredService<CattleReadDbContext>();

        // Assert
        Assert.Equal(QueryTrackingBehavior.TrackAll, writeContext.ChangeTracker.QueryTrackingBehavior);
        Assert.Equal(QueryTrackingBehavior.NoTracking, readContext.ChangeTracker.QueryTrackingBehavior);
    }

    [Fact]
    public void AddCattleDatabaseConfigurations_DoesNotEnableSensitiveDataLogging()
    {
        // Arrange
        using var serviceProvider = BuildCattleDatabaseServices();
        using var scope = serviceProvider.CreateScope();

        // Act
        var writeOptions = scope.ServiceProvider.GetRequiredService<CattleDbContext>()
            .GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>();
        var readOptions = scope.ServiceProvider.GetRequiredService<CattleReadDbContext>()
            .GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>();

        // Assert
        Assert.NotNull(writeOptions);
        Assert.False(writeOptions.IsSensitiveDataLoggingEnabled);
        Assert.NotNull(readOptions);
        Assert.False(readOptions.IsSensitiveDataLoggingEnabled);
    }

    [Fact]
    public void AddCattleDatabaseConfigurations_RegistersLockers()
    {
        // Arrange
        using var serviceProvider = BuildCattleDatabaseServices();

        // Act & Assert
        Assert.IsType<PostgresSubmissionBatchClaimer>(serviceProvider.GetRequiredService<ISubmissionBatchClaimer>());
        Assert.IsType<PostgresSubmissionLocker>(serviceProvider.GetRequiredService<ISubmissionLocker>());
        Assert.IsType<PostgresAnimalLocker>(serviceProvider.GetRequiredService<IAnimalLocker>());
    }

    private static ServiceProvider BuildCattleDatabaseServices()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{PostgresSection}:ReadWriteConnectionString"] = LocalConnectionString,
                [$"{PostgresSection}:ReadOnlyConnectionString"] = LocalConnectionString,
                [$"{PostgresSection}:UseIamAuthentication"] = "false",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCattleDatabaseConfigurations(configuration);

        return services.BuildServiceProvider();
    }
}
