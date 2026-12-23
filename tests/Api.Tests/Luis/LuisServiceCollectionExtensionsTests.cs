// <copyright file="LuisServiceCollectionExtensionsTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Luis;

using Defra.Livestock.Integrations.Luis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

public class LuisServiceCollectionExtensionsTests
{
    [Fact]
    public void TheSettings_WithoutABaseUrl_NeedNoCredentials()
    {
        var options = Options(new Dictionary<string, string?>());

        options.Value.IsConfigured.ShouldBeFalse();
    }

    [Fact]
    public void TheSettings_WithABaseUrlAndEveryCredential_AreValid()
    {
        var options = Options(new Dictionary<string, string?>
        {
            ["LuisApi:BaseUrl"] = "https://luis.example/",
            ["LuisApi:TokenRequest:UserId"] = "lis-user",
            ["LuisApi:TokenRequest:Password"] = "secret",
            ["LuisApi:TokenRequest:CallerId"] = "LIS",
        });

        options.Value.TokenRequest.CallerId.ShouldBe("LIS");
    }

    [Fact]
    public void TheSettings_WithABaseUrlButACredentialMissing_FailValidation()
    {
        var options = Options(new Dictionary<string, string?>
        {
            ["LuisApi:BaseUrl"] = "https://luis.example/",
            ["LuisApi:TokenRequest:UserId"] = "lis-user",
            ["LuisApi:TokenRequest:Password"] = "secret",
        });

        var error = Should.Throw<OptionsValidationException>(() => options.Value);
        error.Message.ShouldContain("CallerId", Case.Sensitive);
    }

    [Fact]
    public void TheCredentials_WhenNoneAreSet_NameAllThreeAsMissing()
    {
        new LuisTokenRequestOptions().Missing().ShouldBe(
        [
            "LuisApi:TokenRequest:UserId",
            "LuisApi:TokenRequest:Password",
            "LuisApi:TokenRequest:CallerId",
        ]);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void TheImportHandler_IsRegisteredOnlyWhenTheConsumerIsOn(string enableConsumer, bool registered)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["LuisQueue:QueueUrl"] = "http://localhost:4566/000000000000/lis_cattle_luis_import.fifo",
            ["LuisQueue:EnableConsumer"] = enableConsumer,
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();

        services.AddLuisIntegration(configuration);

        services.Any(d => d.ServiceType == typeof(ImportLuisTagsHandler) || d.ImplementationType == typeof(ImportLuisTagsHandler))
            .ShouldBe(registered);
    }

    [Fact]
    public async Task TheWorker_WithInvalidSettings_StopsDownloadingButNotTheService()
    {
        var services = new ServiceCollection();
        var worker = new LuisExportWorker(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            new InvalidOptions(),
            Microsoft.Extensions.Options.Options.Create(new LuisQueueOptions { QueueUrl = "q.fifo" }),
            TimeProvider.System,
            NullLogger<LuisExportWorker>.Instance);

        await worker.StartAsync(TestContext.Current.CancellationToken);
        await worker.ExecuteTask!;
        await worker.StopAsync(TestContext.Current.CancellationToken);

        worker.ExecuteTask.IsCompletedSuccessfully.ShouldBeTrue();
    }

    private static IOptions<LuisApiOptions> Options(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLuisIntegration(configuration);
        return services.BuildServiceProvider().GetRequiredService<IOptions<LuisApiOptions>>();
    }

    private sealed class InvalidOptions : IOptions<LuisApiOptions>
    {
        public LuisApiOptions Value => throw new OptionsValidationException("LuisApi", typeof(LuisApiOptions), ["LuisApi:TokenRequest needs UserId, Password and CallerId."]);
    }
}
