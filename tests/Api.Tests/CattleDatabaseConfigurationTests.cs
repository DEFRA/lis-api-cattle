// <copyright file="CattleDatabaseConfigurationTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Data.Locking;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

public class CattleDatabaseConfigurationTests
{
    // PostgresOptions is internal to the SDK, so these tests read its configuration section directly.
    private const string PostgresSection = "Postgres";
    private static readonly string LocalConnectionString = $"Host=localhost;Port=5432;Database=lis_api_cattle;Username=test;Password={TestSecrets.Create()}";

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
        section.GetValue<bool>("UseIamAuthentication").ShouldBeTrue();
        section["ReadWriteConnectionString"].ShouldBe("set in cdp settings");
        section["ReadOnlyConnectionString"].ShouldBe("set in cdp settings");
        section["AwsRegion"].ShouldBe("eu-west-2");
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
        section.GetValue<bool>("UseIamAuthentication").ShouldBeFalse();
        string.IsNullOrWhiteSpace(section["ReadWriteConnectionString"]).ShouldBeFalse();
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
        submissionType.ShouldNotBeNull();
        submissionType.GetTableName().ShouldBe("submission");
        submissionType.GetSchema().ShouldBe("intake");
        (submissionType.FindProperty(nameof(Submission.Reference))?.GetColumnName()).ShouldBe("reference");

        animalType.ShouldNotBeNull();
        animalType.GetTableName().ShouldBe("submission_animal");
        animalType.GetSchema().ShouldBe("intake");

        errorType.ShouldNotBeNull();
        errorType.GetTableName().ShouldBe("submission_animal_error");
        errorType.GetSchema().ShouldBe("intake");
        (errorType.FindProperty(nameof(SubmissionAnimalError.Id))?.GetColumnName()).ShouldBe("id");
        (errorType.FindProperty(nameof(SubmissionAnimalError.AnimalId))?.GetColumnName()).ShouldBe("submission_animal_id");
        (errorType.FindProperty(nameof(SubmissionAnimalError.ErrorCode))?.GetColumnName()).ShouldBe("error_code");
        (errorType.FindProperty(nameof(SubmissionAnimalError.ErrorText))?.GetColumnName()).ShouldBe("error_text");
        (errorType.FindProperty(nameof(SubmissionAnimalError.CreatedAt))?.GetColumnName()).ShouldBe("created_at");
        errorType.FindProperty("CreatedById").ShouldBeNull();
        errorType.FindProperty("DeletedAt").ShouldBeNull();

        // Verifies Set<Submission> does not throw InvalidOperationException
        context.Set<Submission>().ShouldNotBeNull();
    }

    [Theory]
    [InlineData(typeof(Submission), "intake", "submission")]
    [InlineData(typeof(SubmissionAnimal), "intake", "submission_animal")]
    [InlineData(typeof(SubmissionAnimalError), "intake", "submission_animal_error")]
    [InlineData(typeof(Animal), "cattle", "animal")]
    [InlineData(typeof(AnimalError), "cattle", "animal_error")]
    [InlineData(typeof(Movement), "movement", "movement")]
    [InlineData(typeof(MovementError), "movement", "movement_error")]
    [InlineData(typeof(EarTag), "eartag", "eartag")]
    public void CattleDbContext_Model_MapsEachEntityToItsDomainSchema_WithADatabaseAssignedId(Type entity, string schema, string table)
    {
        using var context = new CattleDbContext(
            new DbContextOptionsBuilder<CattleDbContext>().UseInMemoryDatabase("TestDb_" + Guid.NewGuid()).Options);

        var entityType = context.Model.FindEntityType(entity);

        entityType.ShouldNotBeNull();
        entityType.GetSchema().ShouldBe(schema);
        entityType.GetTableName().ShouldBe(table);
        var id = entityType.FindPrimaryKey()!.Properties.Single();
        id.ClrType.ShouldBe(typeof(long));
        id.ValueGenerated.ShouldBe(ValueGenerated.OnAdd);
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
        readEntities.ShouldNotBeEmpty();
        readEntities.ShouldBe(writeEntities);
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
        writeContext.Model.FindEntityType(typeof(Submission)).ShouldNotBeNull();
        readContext.Model.FindEntityType(typeof(Submission)).ShouldNotBeNull();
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
        writeContext.ChangeTracker.QueryTrackingBehavior.ShouldBe(QueryTrackingBehavior.TrackAll);
        readContext.ChangeTracker.QueryTrackingBehavior.ShouldBe(QueryTrackingBehavior.NoTracking);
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
        writeOptions.ShouldNotBeNull();
        writeOptions.IsSensitiveDataLoggingEnabled.ShouldBeFalse();
        readOptions.ShouldNotBeNull();
        readOptions.IsSensitiveDataLoggingEnabled.ShouldBeFalse();
    }

    [Fact]
    public void AddCattleDatabaseConfigurations_RegistersTheAnimalLocker()
    {
        // Arrange
        using var serviceProvider = BuildCattleDatabaseServices();

        // Act & Assert
        serviceProvider.GetRequiredService<IAnimalLocker>().ShouldBeOfType<PostgresAnimalLocker>();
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
