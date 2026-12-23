// <copyright file="Program.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api;

using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using Defra.Livestock.Api.Authentication;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Correlation;
using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Endpoints.Cattle;
using Defra.Livestock.Api.Endpoints.EarTag;
using Defra.Livestock.Api.Endpoints.Health;
using Defra.Livestock.Api.Endpoints.Holding;
using Defra.Livestock.Api.Endpoints.Move;
using Defra.Livestock.Api.Endpoints.Registration;
using Defra.Livestock.Api.Endpoints.Users;
using Defra.Livestock.Api.Exceptions;
using Defra.Livestock.Api.Interfaces;
using Defra.Livestock.Api.Logging;
using Defra.Livestock.Api.Luis;
using Defra.Livestock.Api.Services;
using Defra.Livestock.Integrations.Cads;
using Defra.Livestock.Integrations.Cts;
using Defra.Livestock.Integrations.Krds;
using Defra.Livestock.Integrations.Luis;
using Defra.Livestock.Sdk.Storage.Postgres;
using Defra.Livestock.Sdk.Strategies.Operations.Http.Rest.Client;
using FluentValidation;
using Serilog;

#pragma warning disable S1075 // Using http protocol is insecure. Use https instead
#pragma warning disable S5332 // Using http protocol is insecure. Use https instead

/// <summary>
/// Entry point for the application.
/// </summary>
[ExcludeFromCodeCoverage]
public static class Program
{
    /// <summary>
    /// Application main entry method.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public static async Task Main(string[] args)
    {
        var app = CreateWebApplication(args);
        await app.RunAsync();
    }

    private static WebApplication CreateWebApplication(string[] args)
    {
        var isGeneratingOpenApi =
            Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
        var builder = WebApplication.CreateBuilder(args);

        var configuration = builder.Configuration
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
            .AddJsonFile(
                $"appsettings.{builder.Environment.EnvironmentName}.json",
                optional: true,
                reloadOnChange: true);

        // Local secrets (dotnet user-secrets, such as the LUIS credentials) go after the JSON files, which are added
        // again above, so their empty placeholders do not hide them; environment variables still win.
        if (builder.Environment.IsDevelopment())
        {
            configuration.AddUserSecrets(typeof(Program).Assembly, optional: true);
        }

        configuration
            .AddEnvironmentVariables()
            .AddCommandLine(args);

        ConfigureBuilder(builder, isGeneratingOpenApi, configuration.Build());

        var app = builder.Build();
        return SetupApplication(app, isGeneratingOpenApi);
    }

    private static void ConfigureBuilder(
        WebApplicationBuilder builder,
        bool isGeneratingOpenApi,
        IConfigurationRoot configuration)
    {
        // Log to the CDP platform standard: ECS console output with the correlation ID on every line.
        builder.Services.AddHttpContextAccessor();
        builder.Host.UseSerilog(CdpLogging.Configuration);

        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            options.SerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
        });

        // Add services to the container.
        builder.Services.AddScoped<IHealthService, HealthService>();
        builder.Services.AddHealthChecks();

        builder.Services.AddCattleDatabaseConfigurations(configuration);

        // Problem-details responses for NotFound / validation failures raised by services.
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();

        // Public (v1) and internal (v1-internal) OpenAPI documents per API version.
        builder.Services.AddVersionedOpenApi();

        // Service-to-service authentication: an API key for now, AWS STS later (LREG-560).
        builder.Services.AddServiceToServiceAuthentication(builder.Configuration);

        // Require x-cdp-request-id and put it on every outbound call, from a request or a queue message (Correlation ID
        // standard).
        builder.Services.AddCorrelationId();

        // Upstream connections (KRDS holdings and user accounts, faked by lis-fake-service for now). The REST client
        // must be registered before the strategy factories so it carries the correlation header.
        builder.Services.AddHttpClient<IRestHttpClient, RestHttpClient>().AddCorrelationIdHeader();
        builder.Services.AddKrdsIntegration(builder.Configuration);
        builder.Services.AddScoped<IKrdsService, KrdsService>();

        builder.Services.AddScoped<ICattleService, CattleService>();
        builder.Services.AddScoped<IEarTagService, EarTagService>();
        builder.Services.AddValidatorsFromAssembly(typeof(Program).Assembly);

        if (!isGeneratingOpenApi)
        {
            builder.Services.AddAwsMessagingServices(builder.Configuration);
            builder.Services.AddCadsIntegration(builder.Configuration);

            // CTS is fed the cattle events and its answers are recorded on LIS's records by CtsOutcomeRecorder.
            builder.Services.AddCtsIntegration(builder.Configuration);
            builder.Services.AddScoped<ICtsOutcomeRecorder, CtsOutcomeRecorder>();

            // LUIS: a worker downloads the ear tag export into a FIFO queue; LuisTagImporter writes the tags.
            builder.Services.AddLuisIntegration(builder.Configuration);
            builder.Services.AddScoped<ILuisTagImporter, LuisTagImporter>();
        }
    }

    private static WebApplication SetupApplication(
        WebApplication app,
        bool isGeneratingOpenApi)
    {
        app.UseCdpRequestLogging();
        app.UseExceptionHandler();
        app.UseCorrelationId();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapVersionedOpenApi();

        // Every versioned endpoint requires AuthPolicies.ServiceToService and x-cdp-request-id; health and OpenAPI
        // stay anonymous and need no correlation header.
        app.MapCattleEndpoints();
        app.MapHoldingEndpoints();
        app.MapRegistrationEndpoints();
        app.MapMoveEndpoints();
        app.MapUserEndpoints();
        app.MapEarTagEndpoints();
        app.MapHealthEndpoints();

        if (!isGeneratingOpenApi)
        {
            // Lists every route this instance answers in the start-up logs.
            app.LogEndpointsOnStartup();
        }

        return app;
    }
}
