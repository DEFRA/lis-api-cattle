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

        Assert.False(options.Value.IsConfigured);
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

        Assert.Equal("LIS", options.Value.TokenRequest.CallerId);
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

        var error = Assert.Throws<OptionsValidationException>(() => options.Value);
        Assert.Contains("CallerId", error.Message, StringComparison.Ordinal);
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

        Assert.True(worker.ExecuteTask.IsCompletedSuccessfully);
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
