// <copyright file="AwsMessagingConfigurationTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Amazon.SimpleNotificationService;
using Amazon.SQS;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Messaging;
using Defra.Livestock.Api.Validation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Xunit;

public class AwsMessagingConfigurationTests
{
    [Fact]
    public void AddAwsMessagingServices_WithLocalStack_RegistersRequiredServices()
    {
        var inMemorySettings = new Dictionary<string, string?>
        {
            ["AWS:Region"] = "eu-west-2",
            ["AWS:UseLocalStack"] = "true",
            ["AWS:ServiceUrl"] = "http://localhost:4566",
            ["AWS:EnableBackgroundConsumer"] = "true",
            ["SubmissionValidation:MinDamAgeInMonths"] = "15",
            ["SubmissionValidation:MaxDamAgeInYears"] = "20",
        };

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(inMemorySettings)
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new Mock<Interfaces.ICattleService>().Object);
        services.AddDbContext<Microsoft.EntityFrameworkCore.DbContext, Defra.Livestock.Api.Data.CattleDbContext>(options =>
            Microsoft.EntityFrameworkCore.InMemoryDbContextOptionsExtensions.UseInMemoryDatabase(options, "TestDb"));

        services.AddAwsMessagingServices(configuration);

        var provider = services.BuildServiceProvider();

        provider.GetService<IAmazonSQS>().ShouldNotBeNull();
        provider.GetService<IAmazonSimpleNotificationService>().ShouldNotBeNull();
    }

    [Fact]
    public void AddAwsMessagingServices_WithoutLocalStack_RegistersRequiredServices()
    {
        var inMemorySettings = new Dictionary<string, string?>
        {
            ["AWS:Region"] = "eu-west-2",
            ["AWS:UseLocalStack"] = "false",
            ["AWS:EnableBackgroundConsumer"] = "true",
            ["SubmissionValidation:MinDamAgeInMonths"] = "15",
            ["SubmissionValidation:MaxDamAgeInYears"] = "20",
        };

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(inMemorySettings)
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new Mock<Interfaces.ICattleService>().Object);
        services.AddDbContext<Microsoft.EntityFrameworkCore.DbContext, Defra.Livestock.Api.Data.CattleDbContext>(options =>
            Microsoft.EntityFrameworkCore.InMemoryDbContextOptionsExtensions.UseInMemoryDatabase(options, "TestDb2"));

        services.AddAwsMessagingServices(configuration);

        var provider = services.BuildServiceProvider();

        provider.GetService<IAmazonSQS>().ShouldNotBeNull();
        provider.GetService<IAmazonSimpleNotificationService>().ShouldNotBeNull();
    }

    [Fact]
    public void AppSettings_AwsConfiguration_BindsCorrectly()
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json")
            .Build();

        var awsOptions = configuration.GetSection(AwsMessagingOptions.SectionName).Get<AwsMessagingOptions>();

        awsOptions.ShouldNotBeNull();
        awsOptions.UseLocalStack.ShouldBeFalse();
        awsOptions.Region.ShouldBe("eu-west-2");
        awsOptions.ServiceUrl.ShouldBeNull();
        awsOptions.EnableBackgroundConsumer.ShouldBeTrue();
    }

    [Fact]
    public void AppSettingsDevelopment_AwsConfiguration_BindsCorrectly()
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json")
            .Build();

        var awsOptions = configuration.GetSection(AwsMessagingOptions.SectionName).Get<AwsMessagingOptions>();

        awsOptions.ShouldNotBeNull();
        awsOptions.UseLocalStack.ShouldBeTrue();
        awsOptions.ServiceUrl.ShouldBe("http://localhost:4566");
    }

    [Fact]
    public void AppSettingsDevelopment_Queues_BindByName_WithDefaultsFromAppSettings()
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json")
            .Build();

        var awsOptions = configuration.GetSection(AwsMessagingOptions.SectionName).Get<AwsMessagingOptions>()!;

        var registration = awsOptions.GetQueue(SqsQueueNames.Registration);
        var move = awsOptions.GetQueue(SqsQueueNames.Move);
        registration.QueueUrl.ShouldBe("http://localhost:4566/000000000000/lis_cattle_registration_bundle");
        move.QueueUrl.ShouldBe("http://localhost:4566/000000000000/lis_cattle_move_bundle");
        move.DeadLetterQueueUrl.ShouldBe("http://localhost:4566/000000000000/lis_cattle_move_bundle_dlq");
        registration.DeadLetterQueueUrl.ShouldBe("http://localhost:4566/000000000000/lis_cattle_registration_bundle_dlq");
        move.EnableConsumer.ShouldBeTrue();
        move.VisibilityTimeoutSeconds.ShouldBe(300);
    }

    [Fact]
    public void Queues_SetFromEnvironmentStyleKeys_MergeWithAppSettingsByName()
    {
        // CDP sets AWS__Queues__Move__QueueUrl, which reaches configuration as AWS:Queues:Move:QueueUrl. The key's
        // case need not match appsettings.json.
        var configuration = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json")
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AWS:Queues:move:QueueUrl"] = "https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_move_bundle",
                ["AWS:Queues:Registration:EnableConsumer"] = "false",
            })
            .Build();

        var awsOptions = configuration.GetSection(AwsMessagingOptions.SectionName).Get<AwsMessagingOptions>()!;

        var move = awsOptions.GetQueue(SqsQueueNames.Move);
        move.QueueUrl.ShouldBe("https://sqs.eu-west-2.amazonaws.com/123/lis_cattle_move_bundle");
        move.VisibilityTimeoutSeconds.ShouldBe(300);
        awsOptions.GetQueue(SqsQueueNames.Registration).EnableConsumer.ShouldBeFalse();
    }

    [Fact]
    public void GetQueue_WhenTheQueueIsNotConfigured_ReturnsDefaultsWithNoUrl()
    {
        var queue = new AwsMessagingOptions().GetQueue(SqsQueueNames.Move);

        queue.QueueUrl.ShouldBe(string.Empty);
        queue.EnableConsumer.ShouldBeTrue();
    }
}
