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
        Should.Throw<ArgumentNullException>(act);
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
        Should.Throw<ArgumentNullException>(act);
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
        Should.Throw<ArgumentNullException>(act);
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
        Should.Throw<ArgumentNullException>(act);
    }

    [Fact]
    public async Task CheckDatabaseHealthAsync_WhenInMemoryDbContextCanConnect_ReturnsHealthy()
    {
        // Arrange
        var service = CreateHealthService();

        // Act
        var result = await service.CheckDatabaseHealthAsync(TestContext.Current.CancellationToken);

        // Assert
        result.Status.ShouldBe(nameof(HealthStatus.Healthy));
        result.Description!.ShouldContain("healthy", Case.Insensitive);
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
        result.Status.ShouldBe(nameof(HealthStatus.Unhealthy));

        (result.Description?.Contains("Database health check failed", StringComparison.OrdinalIgnoreCase) == true ||
            result.Description?.Contains("Cannot connect", StringComparison.OrdinalIgnoreCase) == true).ShouldBeTrue();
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
        result.Status.ShouldBe(nameof(HealthStatus.Unhealthy));

        (result.Description?.Contains("timed out", StringComparison.OrdinalIgnoreCase) == true ||
            result.Description?.Contains("failed", StringComparison.OrdinalIgnoreCase) == true).ShouldBeTrue();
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
        result.Status.ShouldBe(nameof(HealthStatus.Healthy));
        result.Description!.ShouldContain("skipped", Case.Insensitive);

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
        result.Status.ShouldBe(nameof(HealthStatus.Healthy));
        result.Data.ShouldNotBeNull();
        result.Data["queueUrl"].ShouldBe(queueUrl);
        result.Data["approximateNumberOfMessages"].ShouldBe(42);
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
        result.Status.ShouldBe(nameof(HealthStatus.Unhealthy));
        result.Description!.ShouldContain("The specified queue does not exist", Case.Sensitive);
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
        result.Status.ShouldBe(nameof(HealthStatus.Healthy));
        (result.Data?["queueUrl"]).ShouldBe(resolvedUrl);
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
        result.Status.ShouldBe(nameof(HealthStatus.Healthy));
        (result.Data?["queueUrl"]).ShouldBe(resolvedUrl);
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
        result.Status.ShouldBe(nameof(HealthStatus.Unhealthy));
        result.Description!.ShouldContain("Queue not accessible", Case.Sensitive);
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
        healthCheckResponse.Status.ShouldBe(nameof(HealthStatus.Healthy));
        healthCheckResponse.Entries.Count.ShouldBe(3);
        healthCheckResponse.Entries["database"].Status.ShouldBe(nameof(HealthStatus.Healthy));
        healthCheckResponse.Entries["queue:registration"].Status.ShouldBe(nameof(HealthStatus.Healthy));
        healthCheckResponse.Entries["queue:move"].Status.ShouldBe(nameof(HealthStatus.Healthy));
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
        healthCheckResponse.Status.ShouldBe(nameof(HealthStatus.Unhealthy));
        healthCheckResponse.Entries["database"].Status.ShouldBe(nameof(HealthStatus.Healthy));
        healthCheckResponse.Entries["queue:registration"].Status.ShouldBe(nameof(HealthStatus.Unhealthy));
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
        result.Status.ShouldBe(nameof(HealthStatus.Unhealthy));
        result.Description!.ShouldContain("timed out", Case.Insensitive);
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
        response.Status.ShouldBe(nameof(HealthStatus.Degraded));
        response.Entries["database"].Status.ShouldBe(nameof(HealthStatus.Healthy));
        response.Entries["queue:registration"].Status.ShouldBe(nameof(HealthStatus.Healthy));
        response.Entries["queue:cads-notifications"].Status.ShouldBe(nameof(HealthStatus.Degraded));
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
        result.Status.ShouldBe(nameof(HealthStatus.Healthy));
        result.Data.ShouldNotBeNull();
        result.Data["approximateNumberOfMessages"].ShouldBe(0);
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

        results.Keys.Order().ShouldBe(["queue:move", "queue:registration"]);
        results["queue:move"].Status.ShouldBe(nameof(HealthStatus.Healthy));
        results["queue:move"].Data!["queueUrl"].ShouldBe(moveQueueUrl);
        results["queue:move"].Data!["approximateNumberOfMessages"].ShouldBe(3);
        results["queue:registration"].Status.ShouldBe(nameof(HealthStatus.Healthy));
        results["queue:registration"].Description!.ShouldContain("skipped", Case.Insensitive);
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

        results["queue:registration"].Status.ShouldBe(nameof(HealthStatus.Healthy));
        results["queue:move"].Status.ShouldBe(nameof(HealthStatus.Unhealthy));
        results["queue:move"].Data!["queueUrl"].ShouldBe(moveQueueUrl);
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

        results.Keys.Order().ShouldBe(["queue:death", "queue:move", "queue:registration"]);
        results["queue:death"].Data!["queueUrl"].ShouldBe(deathQueueUrl);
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
        move.Status.ShouldBe(expectedStatus);
        move.Data!["queueUrl"].ShouldBe(moveQueueUrl);
        move.Data["approximateNumberOfMessages"].ShouldBe(7);
        move.Data["deadLetterQueueUrl"].ShouldBe(moveDlqUrl);
        move.Data["deadLetterApproximateNumberOfMessages"].ShouldBe(int.Parse(deadLetterCount, System.Globalization.CultureInfo.InvariantCulture));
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

        results["queue:move"].Status.ShouldBe(nameof(HealthStatus.Degraded));
        results["queue:move"].Description!.ShouldContain("dead-letter queue could not be checked", Case.Sensitive);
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

        results["queue:move"].Status.ShouldBe(nameof(HealthStatus.Unhealthy));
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
        cads.Status.ShouldBe(nameof(HealthStatus.Degraded));
        cads.Data!["deadLetterApproximateNumberOfMessages"].ShouldBe(4);
        results.Keys.ShouldContain("queue:move");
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
