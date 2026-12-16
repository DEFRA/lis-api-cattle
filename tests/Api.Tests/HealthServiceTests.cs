// <copyright file="HealthServiceTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Amazon.SQS;
using Amazon.SQS.Model;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Jobs;
using Defra.Livestock.Api.Models;
using Defra.Livestock.Api.Services;
using Defra.Livestock.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Quartz;

public sealed class HealthServiceTests : IDisposable
{
    private readonly Mock<ILogger<HealthService>> mockLogger = new();
    private readonly Mock<IAmazonSQS> mockSqs = new();
    private readonly Mock<ISchedulerFactory> mockSchedulerFactory = new();
    private readonly Mock<IScheduler> mockScheduler = new();
    private readonly CattleDbContext defaultDbContext;

    public HealthServiceTests()
    {
        var dbOptions = new DbContextOptionsBuilder<CattleDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        defaultDbContext = new CattleDbContext(dbOptions);
    }

    [Fact]
    public void Constructor_ThrowsArgumentNullException_WhenLoggerIsNull()
    {
        // Arrange
        ILogger<HealthService> logger = null!;

        // Act
        var act = () => new HealthService(
            logger,
            defaultDbContext,
            mockSqs.Object,
            mockSchedulerFactory.Object,
            Options.Create(new AwsMessagingOptions()),
            Options.Create(new CtsPollingJobOptions()));

        // Assert
        Assert.Throws<ArgumentNullException>(act);
    }

    [Fact]
    public void Constructor_ThrowsArgumentNullException_WhenDbContextIsNull()
    {
        // Arrange
        CattleDbContext dbContext = null!;

        // Act
        var act = () => new HealthService(
            mockLogger.Object,
            dbContext,
            mockSqs.Object,
            mockSchedulerFactory.Object,
            Options.Create(new AwsMessagingOptions()),
            Options.Create(new CtsPollingJobOptions()));

        // Assert
        Assert.Throws<ArgumentNullException>(act);
    }

    [Fact]
    public void Constructor_ThrowsArgumentNullException_WhenSqsClientIsNull()
    {
        // Arrange
        IAmazonSQS sqsClient = null!;

        // Act
        var act = () => new HealthService(
            mockLogger.Object,
            defaultDbContext,
            sqsClient,
            mockSchedulerFactory.Object,
            Options.Create(new AwsMessagingOptions()),
            Options.Create(new CtsPollingJobOptions()));

        // Assert
        Assert.Throws<ArgumentNullException>(act);
    }

    [Fact]
    public void Constructor_ThrowsArgumentNullException_WhenSchedulerFactoryIsNull()
    {
        // Arrange
        ISchedulerFactory schedulerFactory = null!;

        // Act
        var act = () => new HealthService(
            mockLogger.Object,
            defaultDbContext,
            mockSqs.Object,
            schedulerFactory,
            Options.Create(new AwsMessagingOptions()),
            Options.Create(new CtsPollingJobOptions()));

        // Assert
        Assert.Throws<ArgumentNullException>(act);
    }

    [Fact]
    public void Constructor_ThrowsArgumentNullException_WhenAwsOptionsIsNull()
    {
        // Arrange
        IOptions<AwsMessagingOptions> awsOptions = null!;

        // Act
        var act = () => new HealthService(
            mockLogger.Object,
            defaultDbContext,
            mockSqs.Object,
            mockSchedulerFactory.Object,
            awsOptions,
            Options.Create(new CtsPollingJobOptions()));

        // Assert
        Assert.Throws<ArgumentNullException>(act);
    }

    [Fact]
    public void Constructor_ThrowsArgumentNullException_WhenCtsJobOptionsIsNull()
    {
        // Arrange
        IOptions<CtsPollingJobOptions> ctsJobOptions = null!;

        // Act
        var act = () => new HealthService(
            mockLogger.Object,
            defaultDbContext,
            mockSqs.Object,
            mockSchedulerFactory.Object,
            Options.Create(new AwsMessagingOptions()),
            ctsJobOptions);

        // Assert
        Assert.Throws<ArgumentNullException>(act);
    }

    [Fact]
    public async Task CheckDatabaseHealthAsync_WhenInMemoryDbContextCanConnect_ReturnsHealthy()
    {
        // Arrange
        var service = CreateHealthService();

        // Act
        var result = await service.CheckDatabaseHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Healthy), result.Status);
        Assert.Contains("healthy", result.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckDatabaseHealthAsync_WhenCanConnectThrowsException_ReturnsUnhealthy()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<CattleDbContext>()
            .UseNpgsql(
                "Host=nonexistent-host-for-health-test;Database=db;Username=u;Password=p;Timeout=1;CommandTimeout=1")
            .Options;

        await using var dbContext = new CattleDbContext(options);
        var service = CreateHealthService(dbContext: dbContext);

        // Act
        var result = await service.CheckDatabaseHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), result.Status);

        Assert.True(
            result.Description?.Contains("Database health check failed", StringComparison.OrdinalIgnoreCase) == true ||
            result.Description?.Contains("Cannot connect", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public async Task CheckDatabaseHealthAsync_WhenTimedOut_ReturnsUnhealthy()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<CattleDbContext>()
            .UseNpgsql("Host=192.0.2.1;Database=db;Username=u;Password=p;Timeout=10;CommandTimeout=10")
            .Options;

        await using var dbContext = new CattleDbContext(options);
        var service = CreateHealthService(
            dbContext: dbContext,
            checkTimeout: TimeSpan.FromMilliseconds(20));

        // Act
        var result = await service.CheckDatabaseHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), result.Status);

        Assert.True(
            result.Description?.Contains("timed out", StringComparison.OrdinalIgnoreCase) == true ||
            result.Description?.Contains("failed", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public async Task CheckQueueHealthAsync_WhenNoQueueUrlConfigured_SkipsCheckAndReturnsHealthy()
    {
        // Arrange
        var awsOptions = Options.Create(new AwsMessagingOptions { SubmissionValidationQueueUrl = string.Empty });

        var service = CreateHealthService(awsOptions: awsOptions);

        // Act
        var result = await service.CheckQueueHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Healthy), result.Status);
        Assert.Contains("skipped", result.Description, StringComparison.OrdinalIgnoreCase);

        mockSqs.Verify(
            s => s.ListQueuesAsync(It.IsAny<ListQueuesRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CheckQueueHealthAsync_WhenQueueUrlConfigured_AndGetQueueAttributesSucceeds_ReturnsHealthy()
    {
        // Arrange
        var queueUrl = "https://sqs.eu-west-2.amazonaws.com/123/submission-validation-queue";
        var awsOptions = Options.Create(new AwsMessagingOptions { SubmissionValidationQueueUrl = queueUrl });

        var getAttributesResponse = new GetQueueAttributesResponse
        {
            Attributes =
                new Dictionary<string, string> { [QueueAttributeName.ApproximateNumberOfMessages] = "42", },
        };

        mockSqs.Setup(s => s.GetQueueAttributesAsync(
                It.Is<GetQueueAttributesRequest>(r => r.QueueUrl == queueUrl),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(getAttributesResponse);

        var service = CreateHealthService(awsOptions: awsOptions);

        // Act
        var result = await service.CheckQueueHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Healthy), result.Status);
        Assert.NotNull(result.Data);
        Assert.Equal(queueUrl, result.Data["queueUrl"]);
        Assert.Equal(42, result.Data["approximateNumberOfMessages"]);
    }

    [Fact]
    public async Task CheckQueueHealthAsync_WhenQueueDoesNotExist_ReturnsUnhealthyWithoutCreatingQueue()
    {
        // Arrange
        var queueUrl = "http://localhost:4566/000000000000/submission-validation-queue";
        var awsOptions = Options.Create(new AwsMessagingOptions
        {
            UseLocalStack = true,
            SubmissionValidationQueueUrl = queueUrl,
        });

        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(It.IsAny<GetQueueAttributesRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new QueueDoesNotExistException("The specified queue does not exist."));

        mockSqs.Setup(s => s.GetQueueUrlAsync(It.IsAny<GetQueueUrlRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new QueueDoesNotExistException("The specified queue does not exist."));

        var service = CreateHealthService(awsOptions: awsOptions);

        // Act
        var result = await service.CheckQueueHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), result.Status);
        Assert.Contains("The specified queue does not exist", result.Description);
        mockSqs.Verify(
            s => s.CreateQueueAsync(It.IsAny<CreateQueueRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CheckQueueHealthAsync_WhenQueueUrlFailsWithQueueDoesNotExist_ResolvesByNameAndReturnsHealthy()
    {
        // Arrange
        var wrongHostUrl = "http://localhost:4566/000000000000/submission-validation-queue";
        var resolvedUrl = "http://localstack:4566/000000000000/submission-validation-queue";
        var awsOptions = Options.Create(new AwsMessagingOptions
        {
            UseLocalStack = false,
            SubmissionValidationQueueUrl = wrongHostUrl,
        });

        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(
                    It.Is<GetQueueAttributesRequest>(r => r.QueueUrl == wrongHostUrl),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(new QueueDoesNotExistException("The specified queue does not exist."));

        mockSqs.Setup(s =>
                s.GetQueueUrlAsync(
                    It.Is<GetQueueUrlRequest>(r => r.QueueName == "submission-validation-queue"),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetQueueUrlResponse { QueueUrl = resolvedUrl });

        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(
                    It.Is<GetQueueAttributesRequest>(r => r.QueueUrl == resolvedUrl),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetQueueAttributesResponse
            {
                Attributes = new Dictionary<string, string>
                {
                    [QueueAttributeName.ApproximateNumberOfMessages] = "5",
                },
            });

        var service = CreateHealthService(awsOptions: awsOptions);

        // Act
        var result = await service.CheckQueueHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Healthy), result.Status);
        Assert.Equal(resolvedUrl, result.Data?["queueUrl"]);
    }

    [Fact]
    public async Task CheckQueueHealthAsync_WhenQueueNameOnlyConfigured_ResolvesUrlAndReturnsHealthy()
    {
        // Arrange
        var queueName = "submission_validation_queue";
        var resolvedUrl = "https://sqs.eu-west-2.amazonaws.com/123/submission_validation_queue";
        var awsOptions = Options.Create(new AwsMessagingOptions
        {
            UseLocalStack = false,
            SubmissionValidationQueueUrl = queueName,
        });

        mockSqs.Setup(s =>
                s.GetQueueUrlAsync(
                    It.Is<GetQueueUrlRequest>(r => r.QueueName == queueName),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetQueueUrlResponse { QueueUrl = resolvedUrl });

        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(
                    It.Is<GetQueueAttributesRequest>(r => r.QueueUrl == resolvedUrl),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetQueueAttributesResponse
            {
                Attributes = new Dictionary<string, string>
                {
                    [QueueAttributeName.ApproximateNumberOfMessages] = "10",
                },
            });

        var service = CreateHealthService(awsOptions: awsOptions);

        // Act
        var result = await service.CheckQueueHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Healthy), result.Status);
        Assert.Equal(resolvedUrl, result.Data?["queueUrl"]);
    }

    [Fact]
    public async Task CheckQueueHealthAsync_WhenSqsThrowsException_ReturnsUnhealthy()
    {
        // Arrange
        var queueUrl = "https://sqs.eu-west-2.amazonaws.com/123/submission-validation-queue";
        var awsOptions = Options.Create(new AwsMessagingOptions { SubmissionValidationQueueUrl = queueUrl });

        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(It.IsAny<GetQueueAttributesRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonSQSException("Queue not accessible"));

        var service = CreateHealthService(awsOptions: awsOptions);

        // Act
        var result = await service.CheckQueueHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), result.Status);
        Assert.Contains("Queue not accessible", result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenAllComponentsAreHealthy_ReturnsHealthy()
    {
        // Arrange
        const string queueUrl = "https://sqs.eu-west-2.amazonaws.com/123/submission-validation-queue";
        var awsOptions = Options.Create(new AwsMessagingOptions { SubmissionValidationQueueUrl = queueUrl });

        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(It.IsAny<GetQueueAttributesRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetQueueAttributesResponse());

        mockSchedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>()))
            .ReturnsAsync(mockScheduler.Object);
        mockScheduler.Setup(s => s.Status).Returns(SchedulerStatus.Running);
        mockScheduler.Setup(s => s.Exists(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var header = CreateTriggerHeader(
            new TriggerKey("test-trigger"),
            TriggerState.Normal,
            DateTimeOffset.UtcNow.AddMinutes(1));
        var pagedResult = new PagedResult<TriggerHeader>([header], false);
        mockScheduler.Setup(s => s.QueryTriggers(It.IsAny<TriggerQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(pagedResult);

        var service = CreateHealthService(awsOptions: awsOptions);

        // Act
        var healthCheckResponse = await service.CheckHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Healthy), healthCheckResponse.Status);
        Assert.Equal(5, healthCheckResponse.Entries.Count);
        Assert.Equal(nameof(HealthStatus.Healthy), healthCheckResponse.Entries["database"].Status);
        Assert.Equal(nameof(HealthStatus.Healthy), healthCheckResponse.Entries["queue"].Status);
        Assert.Equal(nameof(HealthStatus.Healthy), healthCheckResponse.Entries["queue:registration"].Status);
        Assert.Equal(nameof(HealthStatus.Healthy), healthCheckResponse.Entries["queue:move"].Status);
        Assert.Equal(nameof(HealthStatus.Healthy), healthCheckResponse.Entries["quartz"].Status);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenComponentIsUnhealthy_ReturnsUnhealthy()
    {
        // Arrange
        var queueUrl = "https://sqs.eu-west-2.amazonaws.com/123/submission-validation-queue";
        var awsOptions = Options.Create(new AwsMessagingOptions { SubmissionValidationQueueUrl = queueUrl });

        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(It.IsAny<GetQueueAttributesRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonSQSException("Queue is down"));

        mockSchedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>()))
            .ReturnsAsync(mockScheduler.Object);
        mockScheduler.Setup(s => s.Status).Returns(SchedulerStatus.Running);

        var service = CreateHealthService(awsOptions: awsOptions);

        // Act
        var healthCheckResponse = await service.CheckHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), healthCheckResponse.Status);
        Assert.Equal(nameof(HealthStatus.Healthy), healthCheckResponse.Entries["database"].Status);
        Assert.Equal(nameof(HealthStatus.Unhealthy), healthCheckResponse.Entries["queue"].Status);
    }

    [Fact]
    public async Task CheckQueueHealthAsync_WhenSqsTimesOut_ReturnsUnhealthy()
    {
        // Arrange
        const string queueUrl = "https://sqs.eu-west-2.amazonaws.com/123/submission-validation-queue";
        var awsOptions = Options.Create(new AwsMessagingOptions { SubmissionValidationQueueUrl = queueUrl });

        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(It.IsAny<GetQueueAttributesRequest>(), It.IsAny<CancellationToken>()))
            .Returns(async (GetQueueAttributesRequest _, CancellationToken ct) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
                return new GetQueueAttributesResponse();
            });

        var service = CreateHealthService(
            awsOptions: awsOptions,
            checkTimeout: TimeSpan.FromMilliseconds(50));

        // Act
        var result = await service.CheckQueueHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), result.Status);
        Assert.Contains("timed out", result.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckQuartzHealthAsync_WhenSchedulerIsShutdown_ReturnsUnhealthy()
    {
        // Arrange
        mockSchedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>()))
            .ReturnsAsync(mockScheduler.Object);
        mockScheduler.Setup(s => s.Status).Returns(SchedulerStatus.Shutdown);
        mockScheduler.Setup(s => s.SchedulerName).Returns("TestScheduler");

        var service = CreateHealthService();

        // Act
        var result = await service.CheckQuartzHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), result.Status);
        Assert.Contains("shutdown", result.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckQuartzHealthAsync_WhenJobEnabledAndRegisteredWithTrigger_ReturnsHealthy()
    {
        // Arrange
        mockSchedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>()))
            .ReturnsAsync(mockScheduler.Object);
        mockScheduler.Setup(s => s.Status).Returns(SchedulerStatus.Running);
        mockScheduler.Setup(s =>
                s.Exists(It.Is<JobKey>(k => k.Name == nameof(CtsBundlePollingJob)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var nextFire = DateTimeOffset.UtcNow.AddMinutes(5);
        var header = CreateTriggerHeader(new TriggerKey("test-trigger"), TriggerState.Normal, nextFire);
        mockScheduler.Setup(s => s.QueryTriggers(It.IsAny<TriggerQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<TriggerHeader>([header], false));

        var service = CreateHealthService(
            ctsJobOptions: Options.Create(new CtsPollingJobOptions { Enabled = true }));

        // Act
        var result = await service.CheckQuartzHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Healthy), result.Status);
        Assert.Contains("scheduled", result.Description, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(result.Data);
        Assert.Equal(nextFire.ToString("o"), result.Data["nextFireTimeUtc"]);
    }

    [Fact]
    public async Task CheckQuartzHealthAsync_WhenJobEnabledButNotRegistered_ReturnsUnhealthy()
    {
        // Arrange
        mockSchedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>()))
            .ReturnsAsync(mockScheduler.Object);
        mockScheduler.Setup(s => s.Status).Returns(SchedulerStatus.Running);
        mockScheduler.Setup(s => s.Exists(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        mockScheduler.Setup(s => s.QueryTriggers(It.IsAny<TriggerQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<TriggerHeader>([], false));

        var service = CreateHealthService(
            ctsJobOptions: Options.Create(new CtsPollingJobOptions { Enabled = true }));

        // Act
        var result = await service.CheckQuartzHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), result.Status);
        Assert.Contains("not registered", result.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckQuartzHealthAsync_WhenTriggerInErrorState_ReturnsUnhealthy()
    {
        // Arrange
        mockSchedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>()))
            .ReturnsAsync(mockScheduler.Object);
        mockScheduler.Setup(s => s.Status).Returns(SchedulerStatus.Running);
        mockScheduler.Setup(s => s.Exists(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var header = CreateTriggerHeader(new TriggerKey("error-trigger"), TriggerState.Error);
        mockScheduler.Setup(s => s.QueryTriggers(It.IsAny<TriggerQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<TriggerHeader>([header], false));

        var service = CreateHealthService(
            ctsJobOptions: Options.Create(new CtsPollingJobOptions { Enabled = true }));

        // Act
        var result = await service.CheckQuartzHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), result.Status);
        Assert.Contains("Error state", result.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckQuartzHealthAsync_WhenSchedulerTimesOut_ReturnsUnhealthy()
    {
        // Arrange
        mockSchedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>()))
            .Returns(async (CancellationToken ct) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
                return mockScheduler.Object;
            });

        var service = CreateHealthService(
            checkTimeout: TimeSpan.FromMilliseconds(50));

        // Act
        var result = await service.CheckQuartzHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), result.Status);
        Assert.Contains("timed out", result.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckQuartzHealthAsync_WhenSchedulerFactoryReturnsNull_ReturnsUnhealthy()
    {
        // Arrange
        mockSchedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>()))
            .ReturnsAsync((IScheduler)null!);

        var service = CreateHealthService();

        // Act
        var result = await service.CheckQuartzHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), result.Status);
        Assert.Equal("Quartz scheduler instance could not be obtained.", result.Description);
    }

    [Fact]
    public async Task CheckQuartzHealthAsync_WhenJobDisabled_ReturnsHealthy()
    {
        // Arrange
        mockSchedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>()))
            .ReturnsAsync(mockScheduler.Object);
        mockScheduler.Setup(s => s.Status).Returns(SchedulerStatus.Running);
        mockScheduler.Setup(s => s.Exists(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        mockScheduler.Setup(s => s.QueryTriggers(It.IsAny<TriggerQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<TriggerHeader>([], false));

        var service = CreateHealthService(
            ctsJobOptions: Options.Create(new CtsPollingJobOptions { Enabled = false }));

        // Act
        var result = await service.CheckQuartzHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Healthy), result.Status);
        Assert.Contains("disabled by configuration", result.Description, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(result.Data);
    }

    [Fact]
    public async Task CheckQuartzHealthAsync_WhenJobHasNoTriggers_ReturnsDegraded()
    {
        // Arrange
        mockSchedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>()))
            .ReturnsAsync(mockScheduler.Object);
        mockScheduler.Setup(s => s.Status).Returns(SchedulerStatus.Running);
        mockScheduler.Setup(s => s.Exists(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        mockScheduler.Setup(s => s.QueryTriggers(It.IsAny<TriggerQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<TriggerHeader>([], false));

        var service = CreateHealthService(
            ctsJobOptions: Options.Create(new CtsPollingJobOptions { Enabled = true }));

        // Act
        var result = await service.CheckQuartzHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Degraded), result.Status);
        Assert.Contains("has no triggers scheduled", result.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckQuartzHealthAsync_WhenTriggerInPausedState_ReturnsDegraded()
    {
        // Arrange
        mockSchedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>()))
            .ReturnsAsync(mockScheduler.Object);
        mockScheduler.Setup(s => s.Status).Returns(SchedulerStatus.Running);
        mockScheduler.Setup(s => s.Exists(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var header = CreateTriggerHeader(new TriggerKey("paused-trigger"), TriggerState.Paused);
        mockScheduler.Setup(s => s.QueryTriggers(It.IsAny<TriggerQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<TriggerHeader>([header], false));

        var service = CreateHealthService(
            ctsJobOptions: Options.Create(new CtsPollingJobOptions { Enabled = true }));

        // Act
        var result = await service.CheckQuartzHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Degraded), result.Status);
        Assert.Contains("Paused", result.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckQuartzHealthAsync_WhenSchedulerThrowsException_ReturnsUnhealthy()
    {
        // Arrange
        mockSchedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Scheduler crash"));

        var service = CreateHealthService();

        // Act
        var result = await service.CheckQuartzHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), result.Status);
        Assert.Contains("Scheduler crash", result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenComponentIsDegraded_ReturnsDegradedOverall()
    {
        // Arrange
        var queueUrl = "https://sqs.eu-west-2.amazonaws.com/123/submission-validation-queue";
        var awsOptions = Options.Create(new AwsMessagingOptions { SubmissionValidationQueueUrl = queueUrl });
        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(It.IsAny<GetQueueAttributesRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetQueueAttributesResponse());

        mockSchedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>()))
            .ReturnsAsync(mockScheduler.Object);
        mockScheduler.Setup(s => s.Status).Returns(SchedulerStatus.Running);
        mockScheduler.Setup(s => s.Exists(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        mockScheduler.Setup(s => s.QueryTriggers(It.IsAny<TriggerQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<TriggerHeader>([], false));

        var service = CreateHealthService(
            awsOptions: awsOptions,
            ctsJobOptions: Options.Create(new CtsPollingJobOptions { Enabled = true }));

        // Act
        var response = await service.CheckHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Degraded), response.Status);
        Assert.Equal(nameof(HealthStatus.Healthy), response.Entries["database"].Status);
        Assert.Equal(nameof(HealthStatus.Healthy), response.Entries["queue"].Status);
        Assert.Equal(nameof(HealthStatus.Degraded), response.Entries["quartz"].Status);
    }

    [Fact]
    public async Task CheckQueueHealthAsync_WhenAttributesDoNotContainMessageCount_DefaultsToZero()
    {
        // Arrange
        var queueUrl = "https://sqs.eu-west-2.amazonaws.com/123/submission-validation-queue";
        var awsOptions = Options.Create(new AwsMessagingOptions { SubmissionValidationQueueUrl = queueUrl });

        var getAttributesResponse = new GetQueueAttributesResponse
        {
            Attributes = new Dictionary<string, string> { ["SomeOtherAttribute"] = "value", },
        };

        mockSqs.Setup(s => s.GetQueueAttributesAsync(
                It.Is<GetQueueAttributesRequest>(r => r.QueueUrl == queueUrl),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(getAttributesResponse);

        var service = CreateHealthService(awsOptions: awsOptions);

        // Act
        var result = await service.CheckQueueHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Healthy), result.Status);
        Assert.NotNull(result.Data);
        Assert.Equal(0, result.Data["approximateNumberOfMessages"]);
    }

    [Fact]
    public async Task CheckBundleQueuesHealthAsync_ChecksEachConfiguredQueue_AndSkipsOnesWithNoUrl()
    {
        const string moveQueueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_move_bundle";
        var awsOptions = Options.Create(new AwsMessagingOptions
        {
            Queues = { [SqsQueueNames.Move] = new() { QueueUrl = moveQueueUrl } },
        });

        mockSqs.Setup(s => s.GetQueueAttributesAsync(
                It.Is<GetQueueAttributesRequest>(r => r.QueueUrl == moveQueueUrl),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetQueueAttributesResponse
            {
                Attributes = new Dictionary<string, string> { [QueueAttributeName.ApproximateNumberOfMessages] = "3" },
            });

        var service = CreateHealthService(awsOptions: awsOptions);

        var results = await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["queue:move", "queue:registration"], results.Keys.Order());
        Assert.Equal(nameof(HealthStatus.Healthy), results["queue:move"].Status);
        Assert.Equal(moveQueueUrl, results["queue:move"].Data!["queueUrl"]);
        Assert.Equal(3, results["queue:move"].Data!["approximateNumberOfMessages"]);
        Assert.Equal(nameof(HealthStatus.Healthy), results["queue:registration"].Status);
        Assert.Contains("skipped", results["queue:registration"].Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckBundleQueuesHealthAsync_WhenAQueueIsUnreachable_ReportsOnlyThatQueueUnhealthy()
    {
        const string registrationQueueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_registration_bundle";
        const string moveQueueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_move_bundle";
        var awsOptions = Options.Create(new AwsMessagingOptions
        {
            Queues =
            {
                [SqsQueueNames.Registration] = new() { QueueUrl = registrationQueueUrl },
                [SqsQueueNames.Move] = new() { QueueUrl = moveQueueUrl },
            },
        });

        mockSqs.Setup(s => s.GetQueueAttributesAsync(
                It.Is<GetQueueAttributesRequest>(r => r.QueueUrl == registrationQueueUrl),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetQueueAttributesResponse());
        mockSqs.Setup(s => s.GetQueueAttributesAsync(
                It.Is<GetQueueAttributesRequest>(r => r.QueueUrl == moveQueueUrl),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonSQSException("Access denied"));

        var service = CreateHealthService(awsOptions: awsOptions);

        var results = await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken);

        Assert.Equal(nameof(HealthStatus.Healthy), results["queue:registration"].Status);
        Assert.Equal(nameof(HealthStatus.Unhealthy), results["queue:move"].Status);
        Assert.Equal(moveQueueUrl, results["queue:move"].Data!["queueUrl"]);
    }

    [Fact]
    public async Task CheckBundleQueuesHealthAsync_ReportsQueuesConfiguredUnderOtherNames()
    {
        const string deathQueueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_death_bundle";
        var awsOptions = Options.Create(new AwsMessagingOptions
        {
            Queues = { ["Death"] = new() { QueueUrl = deathQueueUrl } },
        });

        mockSqs.Setup(s => s.GetQueueAttributesAsync(It.IsAny<GetQueueAttributesRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetQueueAttributesResponse());

        var service = CreateHealthService(awsOptions: awsOptions);

        var results = await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["queue:death", "queue:move", "queue:registration"], results.Keys.Order());
        Assert.Equal(deathQueueUrl, results["queue:death"].Data!["queueUrl"]);
    }

    [Theory]
    [InlineData("0", "Healthy")]
    [InlineData("2", "Degraded")]
    public async Task CheckBundleQueuesHealthAsync_ReportsTheDeadLetterQueueDepth(string deadLetterCount, string expectedStatus)
    {
        const string moveQueueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_move_bundle";
        const string moveDlqUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_move_bundle_dlq";
        var awsOptions = Options.Create(new AwsMessagingOptions
        {
            Queues = { [SqsQueueNames.Move] = new() { QueueUrl = moveQueueUrl, DeadLetterQueueUrl = moveDlqUrl } },
        });

        SetUpMessageCount(moveQueueUrl, "7");
        SetUpMessageCount(moveDlqUrl, deadLetterCount);

        var service = CreateHealthService(awsOptions: awsOptions);

        var results = await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken);

        var move = results["queue:move"];
        Assert.Equal(expectedStatus, move.Status);
        Assert.Equal(moveQueueUrl, move.Data!["queueUrl"]);
        Assert.Equal(7, move.Data["approximateNumberOfMessages"]);
        Assert.Equal(moveDlqUrl, move.Data["deadLetterQueueUrl"]);
        Assert.Equal(int.Parse(deadLetterCount, System.Globalization.CultureInfo.InvariantCulture), move.Data["deadLetterApproximateNumberOfMessages"]);
    }

    [Fact]
    public async Task CheckBundleQueuesHealthAsync_WhenTheDeadLetterQueueCannotBeChecked_ReportsDegraded()
    {
        const string moveQueueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_move_bundle";
        const string moveDlqUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_move_bundle_dlq";
        var awsOptions = Options.Create(new AwsMessagingOptions
        {
            Queues = { [SqsQueueNames.Move] = new() { QueueUrl = moveQueueUrl, DeadLetterQueueUrl = moveDlqUrl } },
        });

        SetUpMessageCount(moveQueueUrl, "0");
        mockSqs.Setup(s => s.GetQueueAttributesAsync(
                It.Is<GetQueueAttributesRequest>(r => r.QueueUrl == moveDlqUrl),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonSQSException("Access denied"));

        var service = CreateHealthService(awsOptions: awsOptions);

        var results = await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken);

        Assert.Equal(nameof(HealthStatus.Degraded), results["queue:move"].Status);
        Assert.Contains("dead-letter queue could not be checked", results["queue:move"].Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckBundleQueuesHealthAsync_WhenTheQueueItselfFails_ReportsUnhealthyWhateverTheDeadLetterQueue()
    {
        const string moveQueueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_move_bundle";
        const string moveDlqUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_move_bundle_dlq";
        var awsOptions = Options.Create(new AwsMessagingOptions
        {
            Queues = { [SqsQueueNames.Move] = new() { QueueUrl = moveQueueUrl, DeadLetterQueueUrl = moveDlqUrl } },
        });

        mockSqs.Setup(s => s.GetQueueAttributesAsync(
                It.Is<GetQueueAttributesRequest>(r => r.QueueUrl == moveQueueUrl),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonSQSException("Access denied"));
        SetUpMessageCount(moveDlqUrl, "3");

        var service = CreateHealthService(awsOptions: awsOptions);

        var results = await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken);

        Assert.Equal(nameof(HealthStatus.Unhealthy), results["queue:move"].Status);
    }

    [Fact]
    public async Task CheckBundleQueuesHealthAsync_ReportsAnIntegrationsMonitoredQueue_DegradedWhileItsDeadLetterQueueHoldsMessages()
    {
        const string cadsQueueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_cads_notifications";
        const string cadsDlqUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_cads_notifications_dlq";
        SetUpMessageCount(cadsQueueUrl, "0");
        SetUpMessageCount(cadsDlqUrl, "4");

        var service = CreateHealthService(monitoredQueues: [new MonitoredQueue("cads-notifications", cadsQueueUrl, cadsDlqUrl)]);

        var results = await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken);

        var cads = results["queue:cads-notifications"];
        Assert.Equal(nameof(HealthStatus.Degraded), cads.Status);
        Assert.Equal(4, cads.Data!["deadLetterApproximateNumberOfMessages"]);
        Assert.Contains("queue:move", results.Keys);
    }

    public void Dispose()
    {
        defaultDbContext.Dispose();
    }

    private static TriggerHeader CreateTriggerHeader(
        TriggerKey key,
        TriggerState state,
        DateTimeOffset? nextFireTimeUtc = null)
    {
        return new TriggerHeader(
            key,
            new JobKey("test"),
            "test-type",
            "test-desc",
            state,
            DateTimeOffset.UtcNow,
            null,
            nextFireTimeUtc,
            null,
            null,
            0,
            null,
            null,
            0);
    }

    private void SetUpMessageCount(string queueUrl, string count) =>
        mockSqs.Setup(s => s.GetQueueAttributesAsync(
                It.Is<GetQueueAttributesRequest>(r => r.QueueUrl == queueUrl),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetQueueAttributesResponse
            {
                Attributes = new Dictionary<string, string> { [QueueAttributeName.ApproximateNumberOfMessages] = count },
            });

    private HealthService CreateHealthService(
        CattleDbContext? dbContext = null,
        IAmazonSQS? sqsClient = null,
        ISchedulerFactory? schedulerFactory = null,
        IOptions<AwsMessagingOptions>? awsOptions = null,
        IOptions<CtsPollingJobOptions>? ctsJobOptions = null,
        TimeSpan? checkTimeout = null,
        IEnumerable<MonitoredQueue>? monitoredQueues = null)
    {
        return new HealthService(
            mockLogger.Object,
            dbContext ?? defaultDbContext,
            sqsClient ?? mockSqs.Object,
            schedulerFactory ?? mockSchedulerFactory.Object,
            awsOptions ?? Options.Create(new AwsMessagingOptions()),
            ctsJobOptions ?? Options.Create(new CtsPollingJobOptions()),
            checkTimeout,
            monitoredQueues);
    }
}
