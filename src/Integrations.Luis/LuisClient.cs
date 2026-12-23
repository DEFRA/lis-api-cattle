// <copyright file="LuisClient.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Defra.Livestock.Integrations.Luis.Export;
using Defra.Livestock.Messaging.Correlation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Calls the LUIS identification API: <c>POST Api/{v}/RequestToken</c> for a JWT, then <c>GET Hsa/{v}/Export</c> with it
/// as a bearer token. LUIS answers the token request with the bare JWT as text, valid for about 30 minutes. The token
/// is requested on first use and kept for the life of the instance; when LUIS answers 401 it is requested again, once.
/// </summary>
public sealed partial class LuisClient(HttpClient httpClient, IOptions<LuisApiOptions> options, ILogger<LuisClient> logger)
    : ILuisClient
{
    // The property names a JSON token response may use. The API does not document its response.
    private static readonly string[] TokenPropertyNames = ["token", "access_token", "accessToken", "jwt"];

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));

    private string? token;

    /// <inheritdoc />
    public async Task<LuisExportResponse> ExportAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var fresh = token is null;
        token ??= await RequestTokenAsync(settings, cancellationToken);

        using var response = await SendAsync(settings, () => ExportRequest(settings, token), cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized && !fresh)
        {
            LogTokenRefused();
            token = await RequestTokenAsync(settings, cancellationToken);
            using var retried = await SendAsync(settings, () => ExportRequest(settings, token), cancellationToken);
            return await ReadExportAsync(retried, cancellationToken);
        }

        return await ReadExportAsync(response, cancellationToken);
    }

    /// <summary>
    /// Reads the token from a <c>RequestToken</c> response body: the JWT itself, a JSON string, or a JSON object with
    /// a <c>token</c>, <c>access_token</c>, <c>accessToken</c> or <c>jwt</c> property. A <c>Bearer </c> prefix is dropped.
    /// </summary>
    /// <param name="body">The response body.</param>
    /// <returns>The token, or <see langword="null"/> when the body holds none.</returns>
    internal static string? ParseToken(string? body)
    {
        var text = body?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (text[0] is '{' or '"')
        {
            try
            {
                using var document = JsonDocument.Parse(text);
                text = TokenOf(document.RootElement);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        const string bearer = "Bearer ";
        if (text is not null && text.StartsWith(bearer, StringComparison.OrdinalIgnoreCase))
        {
            text = text[bearer.Length..];
        }

        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static string? TokenOf(JsonElement element)
    {
        // ParseToken only parses a body that starts with '{' or '"', so the root is an object or a string.
        if (element.ValueKind == JsonValueKind.String)
        {
            return element.GetString();
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String
                && TokenPropertyNames.Contains(property.Name, StringComparer.OrdinalIgnoreCase))
            {
                return property.Value.GetString();
            }
        }

        return null;
    }

    private static Uri Url(LuisApiOptions settings, string path)
    {
        // A base URL without a trailing slash would lose its last segment when the path is added.
        var baseUri = new UriBuilder(settings.BaseUrl);
        if (!baseUri.Path.EndsWith('/'))
        {
            baseUri.Path += '/';
        }

        return new Uri(baseUri.Uri, path);
    }

    private static HttpRequestMessage ExportRequest(LuisApiOptions settings, string bearerToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Url(settings, $"Hsa/{Uri.EscapeDataString(settings.ApiVersion)}/Export"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        return request;
    }

    private static async Task<LuisExportResponse> ReadExportAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        // Nothing to export is a 200 with an empty page (seen on the sandbox), so a 404 is an error like any other:
        // most likely a wrong base URL or API version.
        EnsureSuccess(response, "Export");

        try
        {
            return await response.Content.ReadFromJsonAsync<LuisExportResponse>(SerializerOptions, cancellationToken)
                ?? throw new LuisRequestException("LUIS answered the export with an empty body.");
        }
        catch (JsonException ex)
        {
            throw new LuisRequestException("LUIS answered the export with a body that is not the export.", ex);
        }
    }

    private static void EnsureSuccess(HttpResponseMessage response, string operation)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new LuisRequestException(
                $"LUIS answered {operation} with {(int)response.StatusCode} {response.ReasonPhrase}.",
                response.StatusCode);
        }
    }

    private async Task<string> RequestTokenAsync(LuisApiOptions settings, CancellationToken cancellationToken)
    {
        var credentials = settings.TokenRequest;
        var missing = credentials.Missing();
        if (missing.Count > 0)
        {
            throw new LuisRequestException($"The LUIS credentials are not configured: set {string.Join(", ", missing)}.");
        }

        // LUIS reads the fields by these exact names, so they are not camel-cased.
        var credentialFields = new Dictionary<string, string>
        {
            ["UserId"] = credentials.UserId,
            ["Password"] = credentials.Password,
            ["CallerId"] = credentials.CallerId,
        };

        using var response = await SendAsync(
            settings,
            () => new HttpRequestMessage(HttpMethod.Post, Url(settings, $"Api/{Uri.EscapeDataString(settings.ApiVersion)}/RequestToken"))
            {
                Content = JsonContent.Create(credentialFields, options: SerializerOptions),
            },
            cancellationToken);

        EnsureSuccess(response, "RequestToken");

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return ParseToken(body) ?? throw new LuisRequestException("LUIS answered RequestToken without a token.");
    }

    private async Task<HttpResponseMessage> SendAsync(
        LuisApiOptions settings,
        Func<HttpRequestMessage> createRequest,
        CancellationToken cancellationToken)
    {
        using var request = createRequest();
        if (!string.IsNullOrWhiteSpace(CorrelationIdContext.Value))
        {
            request.Headers.TryAddWithoutValidation(CorrelationIdContext.HeaderName, CorrelationIdContext.Value);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(settings.TimeoutMilliseconds);

        try
        {
            return await httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LuisRequestException($"LUIS did not answer within {settings.TimeoutMilliseconds} ms.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new LuisRequestException("LUIS could not be reached.", ex);
        }
    }

    [LoggerMessage(LogLevel.Information, "LUIS refused the token, so a new one is requested")]
    private partial void LogTokenRefused();
}
