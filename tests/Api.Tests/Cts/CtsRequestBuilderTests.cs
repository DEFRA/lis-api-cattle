// <copyright file="CtsRequestBuilderTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Cts;

using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Defra.Livestock.Integrations.Cts;
using Defra.Livestock.Messaging.Contracts;

/// <summary>
/// The CTS Birth and Movement requests are built from the cattle events, so CTS gets what LIS recorded.
/// </summary>
public class CtsRequestBuilderTests
{
    private static readonly string CtsOnlineSecretValue = TestSecrets.Create(TestSecrets.CtsOnlinePasswordMaxLength);

    private static readonly XNamespace Births = CtsBirthRequestBuilder.Namespace;
    private static readonly XNamespace Movements = CtsMovementRequestBuilder.Namespace;

    private static readonly CtsWebOptions Options = new()
    {
        Url = "http://cts.test/cts_ws/DefraDataTransferPublicNWSE.asmx",
        ServiceName = "TEST",
        DthUsername = "dth",
        DthPassword = TestSecrets.Create(),
        CtsOnlineUsername = "cts-user",
        CtsOnlinePassword = CtsOnlineSecretValue,
    };

    [Fact]
    public void Births_ValidateAgainstTheCtsSchema_WithAndWithoutOptionalParents()
    {
        // Arrange
        var births = BirthsOf(3);
        births = births with { Births = [.. births.Births, new RecordedBirth("UK 12 3456 100099", new DateOnly(2026, 3, 1), "m", "HF", "UK 12 3456 000002", null, null)] };

        // Act
        var payload = CtsBirthRequestBuilder.Build(births, DateTimeOffset.UtcNow);

        // Assert
        AssertValid(CtsWebClient.AddAuthentication(payload, Options), "register_births_request-V1-0.xsd");
        Assert.Equal(4, XElement.Parse(payload).Descendants(Births + "Birth").Count());
    }

    [Fact]
    public void Births_MapEachBirthToCtsFields_AtTheRegistrationHolding()
    {
        // Act
        var birth = XElement.Parse(CtsBirthRequestBuilder.Build(BirthsOf(1), DateTimeOffset.UtcNow)).Descendants(Births + "Birth").Single();

        // Assert
        Assert.Equal("1", birth.Attribute("RowNum")?.Value);
        Assert.Equal("UK123456100001", birth.Attribute("Etg")?.Value);
        Assert.Equal("2026-02-01", birth.Attribute("Dob")?.Value);
        Assert.Equal("AA", birth.Attribute("Brd")?.Value);
        Assert.Equal("f", birth.Attribute("Sex")?.Value);
        Assert.Equal("UK123456000002", birth.Attribute("GdEtg")?.Value);
        Assert.Equal("UK123456000003", birth.Attribute("SuEtg")?.Value);
        Assert.Equal("UK123456000010", birth.Attribute("SiEtg")?.Value);
        Assert.Equal("10/081/1234", birth.Attribute("BLoc")?.Value);
        Assert.Equal("10/081/1234", birth.Attribute("PLoc")?.Value);
    }

    [Fact]
    public void Births_KeepTheSpacesOfOlderFormatParentTags()
    {
        // Arrange
        var births = BirthsOf(1) with
        {
            Births = [new RecordedBirth("UK123456100001", new DateOnly(2026, 2, 1), "f", "HF", "UKAA2233 00009", "uk a1213  00003", "UK A1213 00003")],
        };

        // Act
        var payload = CtsBirthRequestBuilder.Build(births, DateTimeOffset.UtcNow);

        // Assert
        var birth = XElement.Parse(payload).Descendants(Births + "Birth").Single();
        AssertValid(CtsWebClient.AddAuthentication(payload, Options), "register_births_request-V1-0.xsd");
        Assert.Equal("UKAA2233 00009", birth.Attribute("GdEtg")?.Value);
        Assert.Equal("UK A1213 00003", birth.Attribute("SuEtg")?.Value);
        Assert.Equal("UK A1213 00003", birth.Attribute("SiEtg")?.Value);
    }

    [Fact]
    public void Births_UseTheSubmissionIdAsTheTransactionId_AndNeverHoldTheCredentials()
    {
        // Arrange
        var births = BirthsOf(2);

        // Act
        var payload = CtsBirthRequestBuilder.Build(births, DateTimeOffset.UtcNow);

        // Assert
        Assert.Equal(births.SubmissionId.ToString(), XElement.Parse(payload).Element(Births + "Births")?.Attribute("TxnId")?.Value);
        Assert.Null(XElement.Parse(payload).Element(Births + "Authentication"));
        Assert.DoesNotContain(CtsOnlineSecretValue, payload, StringComparison.Ordinal);
    }

    [Fact]
    public void Births_NumberRowsInEarTagOrder()
    {
        // Arrange
        var births = BirthsOf(3);
        births = births with { Births = [.. births.Births.Reverse()] };

        // Act
        var rows = XElement.Parse(CtsBirthRequestBuilder.Build(births, DateTimeOffset.UtcNow)).Descendants(Births + "Birth")
            .Select(b => b.Attribute("Etg")!.Value);

        // Assert
        Assert.Equal(["UK123456100001", "UK123456100002", "UK123456100003"], rows);
        Assert.Equal(rows, CtsBirthRequestBuilder.OrderedRows(births).Select(r => r.EarTag));
    }

    [Fact]
    public void Births_WithoutAGeneticDamOrAnyBirth_Throw()
    {
        // Arrange
        var noDam = BirthsOf(1) with { Births = [new RecordedBirth("UK123456100001", new DateOnly(2026, 2, 1), "f", "AA", null, null, null)] };

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => CtsBirthRequestBuilder.Build(noDam, DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(() => CtsBirthRequestBuilder.Build(BirthsOf(0), DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData(MovesRecorded.On)]
    [InlineData(MovesRecorded.Off)]
    public void Moves_ValidateAgainstTheCtsSchema_WithTheirDirectionAsTheMovementType(string direction)
    {
        // Act
        var payload = CtsMovementRequestBuilder.Build(MovesOf(direction, 3), DateTimeOffset.UtcNow);

        // Assert
        AssertValid(CtsWebClient.AddAuthentication(payload, Options), "register_movements_request-V1-0.xsd");
        Assert.All(XElement.Parse(payload).Descendants(Movements + "Mov"), m => Assert.Equal(direction, m.Attribute("MType")?.Value));
    }

    [Fact]
    public void Moves_SendEachAnimalAsAMovRowAtTheHolding_InEarTagOrder()
    {
        // Arrange
        var moves = MovesOf(MovesRecorded.Off, 2);
        moves = moves with { Moves = [.. moves.Moves.Reverse()] };

        // Act
        var payload = XElement.Parse(CtsMovementRequestBuilder.Build(moves, DateTimeOffset.UtcNow));

        // Assert
        Assert.Equal(moves.SubmissionId.ToString(), payload.Element(Movements + "Moves")?.Attribute("TxnId")?.Value);
        var rows = payload.Descendants(Movements + "Mov").ToList();
        Assert.Equal(["1", "2"], rows.Select(r => r.Attribute("RowNum")!.Value));
        Assert.Equal(["UK123456100001", "UK123456100002"], rows.Select(r => r.Attribute("Etg")!.Value));
        Assert.All(rows, r => Assert.Equal("10/081/1234", r.Attribute("Loc")?.Value));
        Assert.Equal("2026-11-01", rows[0].Attribute("MDate")?.Value);
    }

    [Fact]
    public void Deaths_AreMovementsOfTypeDeathAtTheHoldingWhereTheAnimalDied()
    {
        // Arrange
        var deaths = new DeathsRecorded
        {
            SubmissionId = Guid.NewGuid(),
            Cph = "20/202/2020",
            RecordedAt = DateTimeOffset.UtcNow,
            Deaths = [new RecordedDeath("UK 12 3456 100001", new DateOnly(2026, 11, 20))],
        };

        // Act
        var payload = CtsMovementRequestBuilder.Build(deaths, DateTimeOffset.UtcNow);

        // Assert
        AssertValid(CtsWebClient.AddAuthentication(payload, Options), "register_movements_request-V1-0.xsd");
        var row = XElement.Parse(payload).Descendants(Movements + "Mov").Single();
        Assert.Equal("death", row.Attribute("MType")?.Value);
        Assert.Equal("20/202/2020", row.Attribute("Loc")?.Value);
        Assert.Equal("UK123456100001", row.Attribute("Etg")?.Value);
        Assert.Equal("2026-11-20", row.Attribute("MDate")?.Value);
    }

    [Fact]
    public void Moves_WithNoAnimals_Throw() =>
        Assert.Throws<ArgumentException>(() => CtsMovementRequestBuilder.Build(MovesOf(MovesRecorded.On, 0), DateTimeOffset.UtcNow));

    internal static BirthsRecorded BirthsOf(int animals) => new()
    {
        SubmissionId = Guid.NewGuid(),
        Cph = "10/081/1234",
        RecordedAt = DateTimeOffset.UtcNow,
        Births = [.. Enumerable.Range(1, animals).Select(Birth)],
    };

    internal static MovesRecorded MovesOf(string direction, int animals) => new()
    {
        SubmissionId = Guid.NewGuid(),
        Cph = "10/081/1234",
        Direction = direction,
        RecordedAt = DateTimeOffset.UtcNow,
        Moves = [.. Enumerable.Range(1, animals).Select(i => new RecordedMove($"UK 12 3456 10000{i}", new DateOnly(2026, 11, i)))],
    };

    private static RecordedBirth Birth(int i) => new(
        $"UK 12 3456 10000{i}",
        new DateOnly(2026, 2, i),
        i % 2 == 0 ? "male" : "female",
        "AA",
        "UK 12 3456 000002",
        "UK 12 3456 000003",
        "UK 12 3456 000010");

    private static void AssertValid(string xml, string schema)
    {
        var schemas = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        schemas.Add(null, Path.Combine(AppContext.BaseDirectory, "Cts", "Schemas", schema));

        var errors = new List<string>();
        XDocument.Parse(xml).Validate(schemas, (_, e) => errors.Add(e.Message));

        Assert.Empty(errors);
    }
}
