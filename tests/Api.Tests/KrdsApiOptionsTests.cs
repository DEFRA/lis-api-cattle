// <copyright file="KrdsApiOptionsTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using System.ComponentModel.DataAnnotations;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Integrations.Krds;
using Microsoft.Extensions.Configuration;
using Xunit;

public class KrdsApiOptionsTests
{
    private static readonly string ClientSecret = TestSecrets.Create();
    private static readonly string GatewayApiKey = TestSecrets.Create();

    public static TheoryData<string, string, string> MissingRequiredFields => new()
    {
        { string.Empty, "client", ClientSecret },
        { "http://localhost:3000/krds/", string.Empty, ClientSecret },
        { "http://localhost:3000/krds/", "client", string.Empty },
    };

    [Fact]
    public void Defaults_AreInitializedCorrectly()
    {
        // Act
        var options = new KrdsApiOptions();

        // Assert
        KrdsApiOptions.SectionName.ShouldBe("KrdsApi");
        options.BaseUrl.ShouldBe(string.Empty);
        options.ClientId.ShouldBe(string.Empty);
        options.ClientSecret.ShouldBe(string.Empty);
        options.GatewayApiKey.ShouldBeNull();
        options.GetHoldingDetailsTimeout.ShouldBe(60_000);
        options.SearchHoldingsTimeout.ShouldBe(60_000);
        options.GetUserAccountTimeout.ShouldBe(60_000);
        options.EnsureUserAccountTimeout.ShouldBe(60_000);
        options.CircuitBreakerConsecutiveFailureThreshold.ShouldBeNull();
        options.CircuitBreakerFailureRatio.ShouldBeNull();
        options.CircuitBreakerSamplingDuration.ShouldBeNull();
        options.CircuitBreakerDurationOfBreak.ShouldBe(30_000);
        options.CircuitBreakerMinimumThroughput.ShouldBeNull();
    }

    [Fact]
    public void Properties_CanBeAssigned()
    {
        // Act
        var options = new KrdsApiOptions
        {
            BaseUrl = "https://fake-service.test/krds/",
            ClientId = "test-client-id",
            ClientSecret = ClientSecret,
            GatewayApiKey = GatewayApiKey,
            GetHoldingDetailsTimeout = 30_000,
            SearchHoldingsTimeout = 40_000,
            GetUserAccountTimeout = 50_000,
            EnsureUserAccountTimeout = 20_000,
            CircuitBreakerConsecutiveFailureThreshold = 5,
            CircuitBreakerFailureRatio = 0.5,
            CircuitBreakerSamplingDuration = 30_000,
            CircuitBreakerDurationOfBreak = 30_000,
            CircuitBreakerMinimumThroughput = 2,
        };

        // Assert
        options.BaseUrl.ShouldBe("https://fake-service.test/krds/");
        options.ClientId.ShouldBe("test-client-id");
        options.ClientSecret.ShouldBe(ClientSecret);
        options.GatewayApiKey.ShouldBe(GatewayApiKey);
        options.GetHoldingDetailsTimeout.ShouldBe(30_000);
        options.SearchHoldingsTimeout.ShouldBe(40_000);
        options.GetUserAccountTimeout.ShouldBe(50_000);
        options.EnsureUserAccountTimeout.ShouldBe(20_000);
        options.CircuitBreakerConsecutiveFailureThreshold.ShouldBe(5);
        options.CircuitBreakerFailureRatio.ShouldBe(0.5);
        options.CircuitBreakerSamplingDuration.ShouldBe(30_000);
        options.CircuitBreakerDurationOfBreak.ShouldBe(30_000);
        options.CircuitBreakerMinimumThroughput.ShouldBe(2);
    }

    [Fact]
    public void Validation_Passes_WhenAllRequiredFieldsArePopulated()
    {
        // Arrange
        var options = new KrdsApiOptions
        {
            BaseUrl = "http://localhost:3000/krds/",
            ClientId = "client",
            ClientSecret = ClientSecret,
        };

        var context = new ValidationContext(options);
        var validationResults = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(options, context, validationResults, validateAllProperties: true);

        // Assert
        isValid.ShouldBeTrue();
        validationResults.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(MissingRequiredFields))]
    public void Validation_Fails_WhenRequiredFieldsAreEmpty(string baseUrl, string clientId, string clientSecret)
    {
        // Arrange
        var options = new KrdsApiOptions
        {
            BaseUrl = baseUrl,
            ClientId = clientId,
            ClientSecret = clientSecret,
        };

        var context = new ValidationContext(options);
        var validationResults = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(options, context, validationResults, validateAllProperties: true);

        // Assert
        isValid.ShouldBeFalse();
        validationResults.ShouldNotBeEmpty();
    }

    [Fact]
    public void AppSettings_KrdsConfiguration_BindsCorrectly()
    {
        // Arrange
        var configuration = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json")
            .Build();

        // Act
        var options = configuration.GetSection(KrdsApiOptions.SectionName).Get<KrdsApiOptions>();

        // Assert
        options.ShouldNotBeNull();
        options.BaseUrl.ShouldBe("http://lis-fake-service/krds/");
        options.ClientId.ShouldBe(string.Empty);
        options.ClientSecret.ShouldBe(string.Empty);
        options.GetHoldingDetailsTimeout.ShouldBe(60_000);
        options.SearchHoldingsTimeout.ShouldBe(60_000);
        options.GetUserAccountTimeout.ShouldBe(60_000);
        options.EnsureUserAccountTimeout.ShouldBe(60_000);
        options.CircuitBreakerConsecutiveFailureThreshold.ShouldBe(5);
        options.CircuitBreakerFailureRatio.ShouldBe(0.5);
        options.CircuitBreakerSamplingDuration.ShouldBe(30_000);
        options.CircuitBreakerDurationOfBreak.ShouldBe(30_000);
        options.CircuitBreakerMinimumThroughput.ShouldBe(10);
    }

    [Fact]
    public void AppSettingsDevelopment_KrdsConfiguration_BindsCorrectly()
    {
        // Arrange
        var configuration = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json")
            .Build();

        // Act
        var options = configuration.GetSection(KrdsApiOptions.SectionName).Get<KrdsApiOptions>();

        // Assert
        options.ShouldNotBeNull();
        options.BaseUrl.ShouldBe("http://localhost:3000/krds/");
        options.ClientId.ShouldBe("local-dev-krds-client");
        options.ClientSecret.ShouldBe("local-dev-krds-secret");
        options.GetHoldingDetailsTimeout.ShouldBe(60_000);
        options.SearchHoldingsTimeout.ShouldBe(60_000);
        options.GetUserAccountTimeout.ShouldBe(60_000);
        options.EnsureUserAccountTimeout.ShouldBe(60_000);
        options.CircuitBreakerConsecutiveFailureThreshold.ShouldBe(5);
        options.CircuitBreakerFailureRatio.ShouldBe(0.5);
        options.CircuitBreakerSamplingDuration.ShouldBe(30_000);
        options.CircuitBreakerDurationOfBreak.ShouldBe(30_000);
        options.CircuitBreakerMinimumThroughput.ShouldBe(10);
    }
}
