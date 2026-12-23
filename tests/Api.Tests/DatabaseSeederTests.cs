// <copyright file="DatabaseSeederTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

public class DatabaseSeederTests
{
    [Fact]
    public async Task SeedDevelopmentDatabaseAsync_WhenHostIsNull_ThrowsArgumentNullException()
    {
        IHost host = null!;
        await Should.ThrowAsync<ArgumentNullException>(() =>
            host.SeedDevelopmentDatabaseAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SeedDevelopmentDataAsync_WhenDbContextIsNull_ThrowsArgumentNullException()
    {
        var logger = NullLogger<DatabaseSeederTests>.Instance;
        await Should.ThrowAsync<ArgumentNullException>(() =>
            DatabaseSeeder.SeedDevelopmentDataAsync(null!, logger, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SeedDevelopmentDatabaseAsync_WhenCattleDbContextNotRegistered_LogsAndReturnsGracefully()
    {
        // Arrange
        var mockEnv = new Mock<IHostEnvironment>();
        mockEnv.Setup(e => e.EnvironmentName).Returns("Development");

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(mockEnv.Object);

        // Do not register CattleDbContext in DI
        var hostServices = services.BuildServiceProvider();
        var mockHost = new Mock<IHost>();
        mockHost.Setup(h => h.Services).Returns(hostServices);

        // Act & Assert (Should complete cleanly without throwing)
        var exception = await Record.ExceptionAsync(() =>
            mockHost.Object.SeedDevelopmentDatabaseAsync(TestContext.Current.CancellationToken));
        exception.ShouldBeNull();
    }

    [Fact]
    public async Task SeedDevelopmentDataAsync_WhenDatabaseIsEmpty_SeedsTestSubmissions()
    {
        // Arrange
        var logger = NullLogger<DatabaseSeederTests>.Instance;
        var dbName = "TestDb_Empty_" + Guid.NewGuid();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<CattleDbContext>(options =>
        {
            options.UseInMemoryDatabase(dbName);
        });

        await using var serviceProvider = services.BuildServiceProvider();
        await using var context = serviceProvider.GetRequiredService<CattleDbContext>();

        // Act
        await DatabaseSeeder.SeedDevelopmentDataAsync(
            context,
            logger,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var submissions = await context.Set<Submission>()
            .Include(s => s.Animals)
            .ThenInclude(a => a.Errors)
            .ToListAsync(TestContext.Current.CancellationToken);

        submissions.ShouldNotBeEmpty();
        submissions.Count.ShouldBe(4);

        // Check CPH 12/345/6789
        var cph12Submissions = submissions.Where(s => s.CountyParishHolding == "12/345/6789").ToList();
        cph12Submissions.Count.ShouldBe(3);

        // Check errors seeded
        var errorSub = cph12Submissions.Single(s => s.Status == Statuses.Error);
        errorSub.Animals.ShouldHaveSingleItem();
        errorSub.Animals.First().Errors.Count.ShouldBe(2);

        // Check CPH 10/081/1234
        var cph10Sub = submissions.Single(s => s.CountyParishHolding == "10/081/1234");
        cph10Sub.Status.ShouldBe(Statuses.Submitted);
        cph10Sub.ClientReference.ShouldBe("REG-MNBX4Q2A");

        // Check sub1 details
        var sub1 = submissions.Single(s => s.ClientReference == "DEV-SUB-001");
        sub1.Status.ShouldBe(Statuses.Complete);
        sub1.SubmittedBy.ShouldBe("DEV-USER");
        sub1.Animals.Count.ShouldBe(2);
        var animal1 = sub1.Animals.First(a => a.EarTag == "UK 12 3456 000001");
        animal1.Breed.ShouldBe("Limousin");
        animal1.Sex.ShouldBe("female");
        animal1.DamType.ShouldBe("natural");
        animal1.DamGeneticEarTag.ShouldBe("UK 12 3456 000099");
        animal1.SireEarTag.ShouldBe("UK 12 3456 000088");
        animal1.SireName.ShouldBe("Highland Bull");
        animal1.DateBirth.ShouldBe(new DateOnly(2025, 3, 15));

        // Check sub2 details
        var sub2 = submissions.Single(s => s.ClientReference == "DEV-SUB-002");
        sub2.Status.ShouldBe(Statuses.Submitted);
        sub2.Animals.ShouldHaveSingleItem();
        var animal3 = sub2.Animals.First();
        animal3.DamType.ShouldBe("surrogate");
        animal3.DamGeneticEarTag.ShouldBe("UK 12 3456 000090");
        animal3.DamSurrogateEarTag.ShouldBe("UK 12 3456 000091");
        animal3.SireName.ShouldBe("Angus Premier");

        // Check sub3 errors
        var sub3 = submissions.Single(s => s.ClientReference == "DEV-SUB-003");
        var errorAnimal = sub3.Animals.First();
        errorAnimal.Errors.ShouldContain(e => e.ErrorCode == "ERR_DAM_NOT_FOUND" && e.ErrorText.Contains("CTS"));
        errorAnimal.Errors.ShouldContain(e => e.ErrorCode == "ERR_INVALID_DOB" && e.ErrorText.Contains("current date"));
    }

    [Fact]
    public async Task SeedDevelopmentDataAsync_WhenDatabaseHasExistingData_DoesNotDuplicate()
    {
        // Arrange
        var logger = NullLogger<DatabaseSeederTests>.Instance;
        var dbName = "TestDb_NotEmpty_" + Guid.NewGuid();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<CattleDbContext>(options =>
        {
            options.UseInMemoryDatabase(dbName);
        });

        await using var serviceProvider = services.BuildServiceProvider();
        await using var context = serviceProvider.GetRequiredService<CattleDbContext>();

        var existing = new Submission("EXISTING-01", "99/999/9999", "TEST-USER", Statuses.Complete);
        await context.Set<Submission>().AddAsync(existing, TestContext.Current.CancellationToken);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        await DatabaseSeeder.SeedDevelopmentDataAsync(
            context,
            logger,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var submissions = await context.Set<Submission>().ToListAsync(TestContext.Current.CancellationToken);
        submissions.ShouldHaveSingleItem();
        submissions[0].ClientReference.ShouldBe("EXISTING-01");
    }

    [Fact]
    public async Task SeedDevelopmentDatabaseAsync_WhenEnvironmentIsDevelopment_SeedsDatabase()
    {
        // Arrange
        var dbName = "TestDb_HostDev_" + Guid.NewGuid();
        var mockEnv = new Mock<IHostEnvironment>();
        mockEnv.Setup(e => e.EnvironmentName).Returns("Development");

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(mockEnv.Object);
        services.AddDbContext<CattleDbContext>(options =>
        {
            options.UseInMemoryDatabase(dbName);
        });

        var hostServices = services.BuildServiceProvider();
        var mockHost = new Mock<IHost>();
        mockHost.Setup(h => h.Services).Returns(hostServices);

        // Act
        await mockHost.Object.SeedDevelopmentDatabaseAsync(TestContext.Current.CancellationToken);

        // Assert
        await using var context = hostServices.GetRequiredService<CattleDbContext>();
        var submissions = await context.Set<Submission>().ToListAsync(TestContext.Current.CancellationToken);
        submissions.ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("dev")]
    [InlineData("Release")]
    public async Task SeedDevelopmentDatabaseAsync_WhenEnvironmentIsNotDevelopment_DoesNotSeed(string envName)
    {
        // Arrange
        var dbName = "TestDb_HostNonDev_" + Guid.NewGuid();
        var mockEnv = new Mock<IHostEnvironment>();
        mockEnv.Setup(e => e.EnvironmentName).Returns(envName);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(mockEnv.Object);
        services.AddDbContext<CattleDbContext>(options =>
        {
            options.UseInMemoryDatabase(dbName);
        });

        var hostServices = services.BuildServiceProvider();
        var mockHost = new Mock<IHost>();
        mockHost.Setup(h => h.Services).Returns(hostServices);

        // Act
        await mockHost.Object.SeedDevelopmentDatabaseAsync(TestContext.Current.CancellationToken);

        // Assert
        await using var context = hostServices.GetRequiredService<CattleDbContext>();
        var submissions = await context.Set<Submission>().ToListAsync(TestContext.Current.CancellationToken);
        submissions.ShouldBeEmpty();
    }

    [Fact]
    public async Task SeedDevelopmentDatabaseAsync_WhenDatabaseConnectionFails_DoesNotThrowAndAllowsStartup()
    {
        // Arrange
        var mockEnv = new Mock<IHostEnvironment>();
        mockEnv.Setup(e => e.EnvironmentName).Returns("Development");

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(mockEnv.Object);

        // Configure with a non-existent connection string that will fail to connect
        services.AddDbContext<CattleDbContext>(options =>
        {
            options.UseNpgsql(
                $"Host=nonexistent-host;Database=lis_test;Username=user;Password={TestSecrets.Create()};Timeout=1;CommandTimeout=1");
        });

        var hostServices = services.BuildServiceProvider();
        var mockHost = new Mock<IHost>();
        mockHost.Setup(h => h.Services).Returns(hostServices);

        // Act & Assert (Should complete without throwing exception)
        var exception = await Record.ExceptionAsync(() =>
            mockHost.Object.SeedDevelopmentDatabaseAsync(TestContext.Current.CancellationToken));
        exception.ShouldBeNull();
    }
}
