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
        XElement.Parse(payload).Descendants(Births + "Birth").Count().ShouldBe(4);
    }

    [Fact]
    public void Births_MapEachBirthToCtsFields_AtTheRegistrationHolding()
    {
        // Act
        var birth = XElement.Parse(CtsBirthRequestBuilder.Build(BirthsOf(1), DateTimeOffset.UtcNow)).Descendants(Births + "Birth").Single();

        // Assert
        (birth.Attribute("RowNum")?.Value).ShouldBe("1");
        (birth.Attribute("Etg")?.Value).ShouldBe("UK123456100001");
        (birth.Attribute("Dob")?.Value).ShouldBe("2026-02-01");
        (birth.Attribute("Brd")?.Value).ShouldBe("AA");
        (birth.Attribute("Sex")?.Value).ShouldBe("f");
        (birth.Attribute("GdEtg")?.Value).ShouldBe("UK123456000002");
        (birth.Attribute("SuEtg")?.Value).ShouldBe("UK123456000003");
        (birth.Attribute("SiEtg")?.Value).ShouldBe("UK123456000010");
        (birth.Attribute("BLoc")?.Value).ShouldBe("10/081/1234");
        (birth.Attribute("PLoc")?.Value).ShouldBe("10/081/1234");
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
        (birth.Attribute("GdEtg")?.Value).ShouldBe("UKAA2233 00009");
        (birth.Attribute("SuEtg")?.Value).ShouldBe("UK A1213 00003");
        (birth.Attribute("SiEtg")?.Value).ShouldBe("UK A1213 00003");
    }

    [Fact]
    public void Births_UseTheSubmissionIdAsTheTransactionId_AndNeverHoldTheCredentials()
    {
        // Arrange
        var births = BirthsOf(2);

        // Act
        var payload = CtsBirthRequestBuilder.Build(births, DateTimeOffset.UtcNow);

        // Assert
        (XElement.Parse(payload).Element(Births + "Births")?.Attribute("TxnId")?.Value).ShouldBe(births.SubmissionId.ToString());
        XElement.Parse(payload).Element(Births + "Authentication").ShouldBeNull();
        payload.ShouldNotContain(CtsOnlineSecretValue, Case.Sensitive);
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
        rows.ShouldBe(["UK123456100001", "UK123456100002", "UK123456100003"]);
        CtsBirthRequestBuilder.OrderedRows(births).Select(r => r.EarTag).ShouldBe(rows);
    }

    [Fact]
    public void Births_WithoutAGeneticDamOrAnyBirth_Throw()
    {
        // Arrange
        var noDam = BirthsOf(1) with { Births = [new RecordedBirth("UK123456100001", new DateOnly(2026, 2, 1), "f", "AA", null, null, null)] };

        // Act & Assert
        Should.Throw<InvalidOperationException>(() => CtsBirthRequestBuilder.Build(noDam, DateTimeOffset.UtcNow));
        Should.Throw<ArgumentException>(() => CtsBirthRequestBuilder.Build(BirthsOf(0), DateTimeOffset.UtcNow));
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
        foreach (var m in XElement.Parse(payload).Descendants(Movements + "Mov"))
        {
            (m.Attribute("MType")?.Value).ShouldBe(direction);
        }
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
        (payload.Element(Movements + "Moves")?.Attribute("TxnId")?.Value).ShouldBe(moves.SubmissionId.ToString());
        var rows = payload.Descendants(Movements + "Mov").ToList();
        rows.Select(r => r.Attribute("RowNum")!.Value).ShouldBe(["1", "2"]);
        rows.Select(r => r.Attribute("Etg")!.Value).ShouldBe(["UK123456100001", "UK123456100002"]);
        foreach (var r in rows)
        {
            (r.Attribute("Loc")?.Value).ShouldBe("10/081/1234");
        }

        (rows[0].Attribute("MDate")?.Value).ShouldBe("2026-11-01");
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
        (row.Attribute("MType")?.Value).ShouldBe("death");
        (row.Attribute("Loc")?.Value).ShouldBe("20/202/2020");
        (row.Attribute("Etg")?.Value).ShouldBe("UK123456100001");
        (row.Attribute("MDate")?.Value).ShouldBe("2026-11-20");
    }

    [Fact]
    public void Moves_WithNoAnimals_Throw() =>
        Should.Throw<ArgumentException>(() => CtsMovementRequestBuilder.Build(MovesOf(MovesRecorded.On, 0), DateTimeOffset.UtcNow));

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

        errors.ShouldBeEmpty();
    }
}
