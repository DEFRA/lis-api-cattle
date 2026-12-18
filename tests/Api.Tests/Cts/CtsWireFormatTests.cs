// <copyright file="CtsWireFormatTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Cts;

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Defra.Livestock.Integrations.Cts;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// CTSWeb runs ancient XML and SOAP libraries, so what LIS sends must match, byte for byte, what the CTS
/// proving-facility sender (cts-evidence) sent: both XML declarations, the namespaces declared on the envelope and
/// their order, the indentation, and the SOAPAction header. The golden files were written in that sender's format,
/// with test credentials. The credentials are random, so the golden files hold placeholders for them (and for the
/// base64 data, which carries one): <see cref="Golden"/> fills them in. If one of these tests fails, compare the change with that sender before updating a golden
/// file.
/// </summary>
public class CtsWireFormatTests
{
    private static readonly CtsWebOptions Options = new()
    {
        Url = "http://cts.test/cts_ws/DefraDataTransferPublicNWSE.asmx",
        ServiceName = "LIS-TEST-SERVICE",
        DthUsername = "dth-user",
        DthPassword = TestSecrets.Create(),
        CtsOnlineUsername = "cts-user",
        CtsOnlinePassword = TestSecrets.Create(TestSecrets.CtsOnlinePasswordMaxLength),
        MaxAttempts = 1,
        RetryDelayMilliseconds = 0,
    };

    private static readonly DateTimeOffset RequestTimeStamp = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheEnvelopeMatchesTheProvingFacilitySenderByteForByte()
    {
        // Act
        var envelope = Envelope();

        // Assert
        Assert.Equal(Golden("get-birth-results-envelope.xml"), envelope);
    }

    [Fact]
    public void TheBase64DataMatchesTheProvingFacilitySenderByteForByte()
    {
        // Act
        var data = XElement.Parse(Envelope()).Descendants(CtsWebClient.DefraNamespace + "data").Single().Value;

        // Assert
        Assert.Equal(Golden("get-birth-results-data.xml"), Encoding.UTF8.GetString(Convert.FromBase64String(data)));
    }

    [Fact]
    public async Task TheRequestIsPostedAsUtf8TextXmlWithAnUnquotedSoapAction()
    {
        // Arrange
        using var handler = new CapturingHandler();
        using var httpClient = new HttpClient(handler);
        var client = new CtsWebClient(httpClient, Microsoft.Extensions.Options.Options.Create(Options), NullLogger<CtsWebClient>.Instance);

        // Act
        await client.GetResultsAsync(CtsRequestKinds.Births, 4242, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["http://www.defra.gov.uk/TransferDataHex"], handler.SoapAction);
        Assert.Equal("text/xml; charset=utf-8", handler.ContentType);
    }

    private static string Envelope()
    {
        var request = CtsWebClient.AddAuthentication(CtsGetResultsRequestBuilder.Build(4242, RequestTimeStamp), Options);
        return CtsWebClient.BuildEnvelope(Options, CtsGetResultsRequestBuilder.BirthResultsOperation, request);
    }

    private static string Golden(string name)
    {
        var data = GoldenTemplate("get-birth-results-data.xml")
            .Replace("{CtsOnlinePassword}", Options.CtsOnlinePassword, StringComparison.Ordinal);
        if (name == "get-birth-results-data.xml")
        {
            return data;
        }

        return GoldenTemplate(name)
            .Replace("{DthPasswordMd5}", Md5(Options.DthPassword), StringComparison.Ordinal)
            .Replace("{Data}", Convert.ToBase64String(Encoding.UTF8.GetBytes(data)), StringComparison.Ordinal);
    }

    // Editors add a final newline; what LIS sends has none.
    private static string GoldenTemplate(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Cts", "Golden", name)).ReplaceLineEndings("\n").TrimEnd('\n');

#pragma warning disable CA5351, S4790 // CTS takes the DTH password as an MD5 hash; this only reproduces it.
    private static string Md5(string value) => Convert.ToHexStringLower(MD5.HashData(Encoding.ASCII.GetBytes(value)));
#pragma warning restore CA5351, S4790

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public IEnumerable<string>? SoapAction { get; private set; }

        public string? ContentType { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            SoapAction = request.Headers.GetValues("SOAPAction").ToList();
            ContentType = request.Content?.Headers.ContentType?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }
}
