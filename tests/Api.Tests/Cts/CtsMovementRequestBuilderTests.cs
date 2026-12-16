// <copyright file="CtsMovementRequestBuilderTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Cts;

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Defra.Livestock.Api.Cts;
using Defra.Livestock.Api.Models.Requests;

public class CtsMovementRequestBuilderTests
{
    private static readonly XNamespace Ns = CtsMovementRequestBuilder.Namespace;

    private static readonly DateTimeOffset TimeStamp = DateTimeOffset.Parse("2026-12-10T10:00:00Z", CultureInfo.InvariantCulture);

    private static readonly CtsWebOptions Options = new()
    {
        Url = "http://cts.test/cts_ws/DefraDataTransferPublicNWSE.asmx",
        ServiceName = "TEST",
        DthUsername = "dth",
        DthPassword = "dth-secret",
        CtsOnlineUsername = "cts-user",
        CtsOnlinePassword = "cts-secret",
    };

    [Theory]
    [InlineData("on")]
    [InlineData("off")]
    public void Build_ProducesARequestThatValidatesAgainstTheCtsSchema(string direction)
    {
        var payload = CtsMovementRequestBuilder.Build(Guid.NewGuid(), Bundle(direction, 3), TimeStamp);

        AssertValidAgainstSchema(CtsWebClient.AddAuthentication(payload, Options));
    }

    [Fact]
    public void Build_UsesTheSubmissionIdAsTheTransactionIdAndHasNoAuthentication()
    {
        var submissionId = Guid.NewGuid();

        var document = XElement.Parse(CtsMovementRequestBuilder.Build(submissionId, Bundle("off", 1), TimeStamp));

        Assert.Equal(Ns + "RegMovs", document.Name);
        Assert.Equal("2026-12-10T10:00:00Z", document.Attribute("RequestTimeStamp")?.Value);
        Assert.Equal(submissionId.ToString("D"), document.Element(Ns + "Moves")?.Attribute("TxnId")?.Value);
        Assert.Null(document.Element(Ns + "Authentication"));
    }

    [Fact]
    public void Build_SendsEachAnimalAsAMovRowAtTheHoldingInCtsForm()
    {
        var bundle = Bundle(" ON ", 1);
        bundle.Animals[0].EarTag = "uk 12 3456 100003";

        var mov = Assert.Single(XElement.Parse(CtsMovementRequestBuilder.Build(Guid.NewGuid(), bundle, TimeStamp)).Descendants(Ns + "Mov"));

        Assert.Equal("1", mov.Attribute("RowNum")?.Value);
        Assert.Equal("UK123456100003", mov.Attribute("Etg")?.Value);
        Assert.Equal("10/081/1234", mov.Attribute("Loc")?.Value);
        Assert.Equal("on", mov.Attribute("MType")?.Value);
        Assert.Equal("2026-11-01", mov.Attribute("MDate")?.Value);
    }

    [Fact]
    public void Build_NumbersRowsInEarTagOrderSoTheSameBundleAlwaysGivesTheSameRows()
    {
        var bundle = Bundle("off", 0);
        bundle.Animals.Add(new AnimalMoveRequest { EarTag = "UK 12 3456 100009", DateOfMove = new DateOnly(2026, 11, 3) });
        bundle.Animals.Add(new AnimalMoveRequest { EarTag = "UK 12 3456 100001", DateOfMove = new DateOnly(2026, 11, 1) });

        var rows = XElement.Parse(CtsMovementRequestBuilder.Build(Guid.NewGuid(), bundle, TimeStamp))
            .Descendants(Ns + "Mov")
            .Select(m => (Row: m.Attribute("RowNum")?.Value, EarTag: m.Attribute("Etg")?.Value))
            .ToList();

        Assert.Equal([("1", "UK123456100001"), ("2", "UK123456100009")], rows);
    }

    [Fact]
    public void Build_WithNoAnimals_Throws()
    {
        Assert.Throws<ArgumentException>(() => CtsMovementRequestBuilder.Build(Guid.NewGuid(), Bundle("on", 0), TimeStamp));
    }

    [Fact]
    public void Build_WithAnAnimalWithoutAnEarTag_Throws()
    {
        var bundle = Bundle("on", 1);
        bundle.Animals[0].EarTag = " ";

        Assert.Throws<InvalidOperationException>(() => CtsMovementRequestBuilder.Build(Guid.NewGuid(), bundle, TimeStamp));
    }

    private static MoveBundleRequest Bundle(string direction, int animals)
    {
        var bundle = new MoveBundleRequest
        {
            ClientReference = "MOV-1061",
            Holding = new HoldingRequest { Cph = "10/081/1234" },
            SubmittedBy = "system",
            Direction = direction,
        };

        for (var i = 1; i <= animals; i++)
        {
            bundle.Animals.Add(new AnimalMoveRequest { EarTag = $"UK 12 3456 10000{i}", DateOfMove = new DateOnly(2026, 11, i) });
        }

        return bundle;
    }

    private static void AssertValidAgainstSchema(string xml)
    {
        var schemas = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        schemas.Add(null, Path.Combine(AppContext.BaseDirectory, "Cts", "Schemas", "register_movements_request-V1-0.xsd"));

        var errors = new List<string>();
        XDocument.Parse(xml).Validate(schemas, (_, e) => errors.Add(e.Message));

        Assert.Empty(errors);
    }
}
