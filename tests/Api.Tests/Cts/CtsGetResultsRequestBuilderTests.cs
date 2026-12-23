// <copyright file="CtsGetResultsRequestBuilderTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Cts;

using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Defra.Livestock.Integrations.Cts;

public class CtsGetResultsRequestBuilderTests
{
    private static readonly string CtsOnlinePasswordValue = TestSecrets.Create(TestSecrets.CtsOnlinePasswordMaxLength);

    private static readonly CtsWebOptions Options = new()
    {
        CtsOnlineUsername = "cts-user",
        CtsOnlinePassword = CtsOnlinePasswordValue,
    };

    [Fact]
    public void Build_WithCredentials_ProducesARequestThatValidatesAgainstTheCtsSchema()
    {
        var payload = CtsGetResultsRequestBuilder.Build(4242, DateTimeOffset.Parse("2026-11-18T09:00:00Z", System.Globalization.CultureInfo.InvariantCulture));

        var request = CtsWebClient.AddAuthentication(payload, Options);

        var schemas = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        schemas.Add(null, Path.Combine(AppContext.BaseDirectory, "Cts", "Schemas", "get_asynchronous_results-V1-0.xsd"));
        var errors = new List<string>();
        XDocument.Parse(request).Validate(schemas, (_, e) => errors.Add(e.Message));
        errors.ShouldBeEmpty();
    }

    [Fact]
    public void Build_CarriesTheReceiptNumberAndTimeStamp()
    {
        var root = XElement.Parse(CtsGetResultsRequestBuilder.Build(4242, DateTimeOffset.Parse("2026-11-18T09:00:00+01:00", System.Globalization.CultureInfo.InvariantCulture)));

        root.Name.ShouldBe(CtsGetResultsRequestBuilder.Namespace + "GetResults");
        (root.Element(CtsGetResultsRequestBuilder.Namespace + "Receipt")?.Attribute("Num")?.Value).ShouldBe("4242");
        (root.Attribute("RequestTimeStamp")?.Value).ShouldBe("2026-11-18T08:00:00Z");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Build_WithoutAValidReceipt_Throws(long receiptNumber)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => CtsGetResultsRequestBuilder.Build(receiptNumber, DateTimeOffset.UtcNow));
    }
}
