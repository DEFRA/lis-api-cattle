// <copyright file="HealthServiceTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Amazon.SQS;
using Amazon.SQS.Model;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Models;
using Defra.Livestock.Api.Services;
using Defra.Livestock.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

public sealed class HealthServiceTests : IDisposable
{
    private readonly Mock<ILogger<HealthService>> mockLogger = new();
    private readonly Mock<IAmazonSQS> mockSqs = new();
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
            Options.Create(new AwsMessagingOptions()));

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
            Options.Create(new AwsMessagingOptions()));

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
            Options.Create(new AwsMessagingOptions()));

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
            awsOptions);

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
                $"Host=nonexistent-host-for-health-test;Database=db;Username=u;Password={TestSecrets.Create()};Timeout=1;CommandTimeout=1")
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
            .UseNpgsql($"Host=192.0.2.1;Database=db;Username=u;Password={TestSecrets.Create()};Timeout=10;CommandTimeout=10")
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
    public async Task CheckBundleQueuesHealthAsync_RegistrationQueue_WhenNoQueueUrlConfigured_SkipsCheckAndReturnsHealthy()
    {
        // Arrange
        var awsOptions = Options.Create(RegistrationQueue(string.Empty));

        var service = CreateHealthService(awsOptions: awsOptions);

        // Act
        var result = (await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken))["queue:registration"];

        // Assert
        Assert.Equal(nameof(HealthStatus.Healthy), result.Status);
        Assert.Contains("skipped", result.Description, StringComparison.OrdinalIgnoreCase);

        mockSqs.Verify(
            s => s.ListQueuesAsync(It.IsAny<ListQueuesRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CheckBundleQueuesHealthAsync_RegistrationQueue_WhenQueueUrlConfigured_AndGetQueueAttributesSucceeds_ReturnsHealthy()
    {
        // Arrange
        var queueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_registration_bundle";
        var awsOptions = Options.Create(RegistrationQueue(queueUrl));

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
        var result = (await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken))["queue:registration"];

        // Assert
        Assert.Equal(nameof(HealthStatus.Healthy), result.Status);
        Assert.NotNull(result.Data);
        Assert.Equal(queueUrl, result.Data["queueUrl"]);
        Assert.Equal(42, result.Data["approximateNumberOfMessages"]);
    }

    [Fact]
    public async Task CheckBundleQueuesHealthAsync_RegistrationQueue_WhenQueueDoesNotExist_ReturnsUnhealthyWithoutCreatingQueue()
    {
        // Arrange
        var queueUrl = "http://localhost:4566/000000000000/lis_cattle_registration_bundle";
        var awsOptions = Options.Create(new AwsMessagingOptions
        {
            UseLocalStack = true,
            Queues = { [SqsQueueNames.Registration] = new AwsSqsOptions { QueueUrl = queueUrl } },
        });

        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(It.IsAny<GetQueueAttributesRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new QueueDoesNotExistException("The specified queue does not exist."));

        mockSqs.Setup(s => s.GetQueueUrlAsync(It.IsAny<GetQueueUrlRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new QueueDoesNotExistException("The specified queue does not exist."));

        var service = CreateHealthService(awsOptions: awsOptions);

        // Act
        var result = (await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken))["queue:registration"];

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), result.Status);
        Assert.Contains("The specified queue does not exist", result.Description);
        mockSqs.Verify(
            s => s.CreateQueueAsync(It.IsAny<CreateQueueRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CheckBundleQueuesHealthAsync_RegistrationQueue_WhenQueueUrlFailsWithQueueDoesNotExist_ResolvesByNameAndReturnsHealthy()
    {
        // Arrange
        var wrongHostUrl = "http://localhost:4566/000000000000/lis_cattle_registration_bundle";
        var resolvedUrl = "http://localstack:4566/000000000000/lis_cattle_registration_bundle";
        var awsOptions = Options.Create(new AwsMessagingOptions
        {
            UseLocalStack = false,
            Queues = { [SqsQueueNames.Registration] = new AwsSqsOptions { QueueUrl = wrongHostUrl } },
        });

        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(
                    It.Is<GetQueueAttributesRequest>(r => r.QueueUrl == wrongHostUrl),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(new QueueDoesNotExistException("The specified queue does not exist."));

        mockSqs.Setup(s =>
                s.GetQueueUrlAsync(
                    It.Is<GetQueueUrlRequest>(r => r.QueueName == "lis_cattle_registration_bundle"),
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
        var result = (await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken))["queue:registration"];

        // Assert
        Assert.Equal(nameof(HealthStatus.Healthy), result.Status);
        Assert.Equal(resolvedUrl, result.Data?["queueUrl"]);
    }

    [Fact]
    public async Task CheckBundleQueuesHealthAsync_RegistrationQueue_WhenQueueNameOnlyConfigured_ResolvesUrlAndReturnsHealthy()
    {
        // Arrange
        var queueName = "lis_cattle_registration_bundle";
        var resolvedUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_registration_bundle";
        var awsOptions = Options.Create(new AwsMessagingOptions
        {
            UseLocalStack = false,
            Queues = { [SqsQueueNames.Registration] = new AwsSqsOptions { QueueUrl = queueName } },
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
        var result = (await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken))["queue:registration"];

        // Assert
        Assert.Equal(nameof(HealthStatus.Healthy), result.Status);
        Assert.Equal(resolvedUrl, result.Data?["queueUrl"]);
    }

    [Fact]
    public async Task CheckBundleQueuesHealthAsync_RegistrationQueue_WhenSqsThrowsException_ReturnsUnhealthy()
    {
        // Arrange
        var queueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_registration_bundle";
        var awsOptions = Options.Create(RegistrationQueue(queueUrl));

        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(It.IsAny<GetQueueAttributesRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonSQSException("Queue not accessible"));

        var service = CreateHealthService(awsOptions: awsOptions);

        // Act
        var result = (await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken))["queue:registration"];

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), result.Status);
        Assert.Contains("Queue not accessible", result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenAllComponentsAreHealthy_ReturnsHealthy()
    {
        // Arrange
        const string queueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_registration_bundle";
        var awsOptions = Options.Create(RegistrationQueue(queueUrl));

        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(It.IsAny<GetQueueAttributesRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetQueueAttributesResponse());

        var service = CreateHealthService(awsOptions: awsOptions);

        // Act
        var healthCheckResponse = await service.CheckHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Healthy), healthCheckResponse.Status);
        Assert.Equal(3, healthCheckResponse.Entries.Count);
        Assert.Equal(nameof(HealthStatus.Healthy), healthCheckResponse.Entries["database"].Status);
        Assert.Equal(nameof(HealthStatus.Healthy), healthCheckResponse.Entries["queue:registration"].Status);
        Assert.Equal(nameof(HealthStatus.Healthy), healthCheckResponse.Entries["queue:move"].Status);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenComponentIsUnhealthy_ReturnsUnhealthy()
    {
        // Arrange
        var queueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_registration_bundle";
        var awsOptions = Options.Create(RegistrationQueue(queueUrl));

        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(It.IsAny<GetQueueAttributesRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonSQSException("Queue is down"));

        var service = CreateHealthService(awsOptions: awsOptions);

        // Act
        var healthCheckResponse = await service.CheckHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), healthCheckResponse.Status);
        Assert.Equal(nameof(HealthStatus.Healthy), healthCheckResponse.Entries["database"].Status);
        Assert.Equal(nameof(HealthStatus.Unhealthy), healthCheckResponse.Entries["queue:registration"].Status);
    }

    [Fact]
    public async Task CheckBundleQueuesHealthAsync_RegistrationQueue_WhenSqsTimesOut_ReturnsUnhealthy()
    {
        // Arrange
        const string queueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_registration_bundle";
        var awsOptions = Options.Create(RegistrationQueue(queueUrl));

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
        var result = (await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken))["queue:registration"];

        // Assert
        Assert.Equal(nameof(HealthStatus.Unhealthy), result.Status);
        Assert.Contains("timed out", result.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenComponentIsDegraded_ReturnsDegradedOverall()
    {
        // Arrange
        var queueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_registration_bundle";
        var awsOptions = Options.Create(RegistrationQueue(queueUrl));
        mockSqs.Setup(s =>
                s.GetQueueAttributesAsync(It.IsAny<GetQueueAttributesRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetQueueAttributesResponse());

        const string cadsQueueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_cads_notifications";
        const string cadsDlqUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_cads_notifications_dlq";
        SetUpMessageCount(cadsQueueUrl, "0");
        SetUpMessageCount(cadsDlqUrl, "1");

        var service = CreateHealthService(
            awsOptions: awsOptions,
            monitoredQueues: [new MonitoredQueue("cads-notifications", cadsQueueUrl, cadsDlqUrl)]);

        // Act
        var response = await service.CheckHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(nameof(HealthStatus.Degraded), response.Status);
        Assert.Equal(nameof(HealthStatus.Healthy), response.Entries["database"].Status);
        Assert.Equal(nameof(HealthStatus.Healthy), response.Entries["queue:registration"].Status);
        Assert.Equal(nameof(HealthStatus.Degraded), response.Entries["queue:cads-notifications"].Status);
    }

    [Fact]
    public async Task CheckBundleQueuesHealthAsync_RegistrationQueue_WhenAttributesDoNotContainMessageCount_DefaultsToZero()
    {
        // Arrange
        var queueUrl = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_registration_bundle";
        var awsOptions = Options.Create(RegistrationQueue(queueUrl));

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
        var result = (await service.CheckBundleQueuesHealthAsync(TestContext.Current.CancellationToken))["queue:registration"];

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

    private static AwsMessagingOptions RegistrationQueue(string queueUrl) =>
        new() { Queues = { [SqsQueueNames.Registration] = new AwsSqsOptions { QueueUrl = queueUrl } } };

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
        IOptions<AwsMessagingOptions>? awsOptions = null,
        TimeSpan? checkTimeout = null,
        IEnumerable<MonitoredQueue>? monitoredQueues = null)
    {
        return new HealthService(
            mockLogger.Object,
            dbContext ?? defaultDbContext,
            sqsClient ?? mockSqs.Object,
            awsOptions ?? Options.Create(new AwsMessagingOptions()),
            checkTimeout,
            monitoredQueues);
    }
}
