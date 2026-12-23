// <copyright file="LuisExportMapperTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Luis;

using System.Text.Json;
using Defra.Livestock.Integrations.Luis;
using Defra.Livestock.Integrations.Luis.Export;

public class LuisExportMapperTests
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private static LuisExportResponse Page => JsonSerializer.Deserialize<LuisExportResponse>(LuisSamples.PageJson, SerializerOptions)!;

    [Fact]
    public void ToMessages_MapsEachRecordWithWhatLisKeeps()
    {
        var message = LuisExportMapper.ToMessages(Page, 200).ShouldHaveSingleItem();

        message.ExportIds.ShouldBe([111484]);
        (message.Part, message.Parts).ShouldBe((1, 1));
        message.Tags[0].ShouldBe(
            new LuisTagRecord
            {
                Tag = "UK240001304599",
                ForTag = 1,
                Status = "New",
                Cph = "01/001/0003",
                Herd = "240001",
                Country = "UK",
                Colour = "Yellow",
                OrderType = "Conventional",
                OrderDate = new DateTimeOffset(2026, 8, 28, 15, 3, 2, 659, TimeSpan.FromHours(1)).AddTicks(3015),
                DefraRef = "5445054",
                ReplicaCount = 0,
                Manufacturer = new LuisTagManufacturer("33", "Allflex UK Group Ltd"),
                Specification = new LuisTagSpecification("1085", "Ultra Junior Visual", false, true, false, "050_0", null, "Flag"),
            });
        message.Tags[1].ForTag.ShouldBe(2);
        message.Tags[1].Specification!.TagClass.ShouldBe("Button");
    }

    [Fact]
    public void ToMessages_LeavesTheKeepersDetailsOut()
    {
        var json = JsonSerializer.Serialize(LuisExportMapper.ToMessages(Page, 200));

        json.ShouldNotContain("A Keeper", Case.Sensitive);
        json.ShouldNotContain("ZZ99", Case.Sensitive);
    }

    [Fact]
    public void ToMessages_SplitsALargePageIntoParts_InOrder()
    {
        var records = Enumerable.Range(1, 5).Select(i => Page.Tags![0] with { ForTag = i }).ToList();

        var messages = LuisExportMapper.ToMessages(new LuisExportResponse { Tags = records, Records = 5 }, 2);

        messages.Select(m => m.Part).ShouldBe([1, 2, 3]);
        messages.ShouldAllBe(m => m.Parts == 3);
        messages.SelectMany(m => m.Tags).Select(t => t.ForTag).ShouldBe([1, 2, 3, 4, 5]);
    }

    [Fact]
    public void ToMessages_ForAnEmptyPage_ReturnsNone()
    {
        LuisExportMapper.ToMessages(new LuisExportResponse { Tags = [], Further = false }, 200).ShouldBeEmpty();
        LuisExportMapper.ToMessages(new LuisExportResponse { Tags = null }, 200).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("2026-08-28T15:03:02", "2026-08-28T15:03:02+01:00")] // British Summer Time
    [InlineData("2026-01-28T15:03:02", "2026-01-28T15:03:02+00:00")] // Greenwich Mean Time
    [InlineData("2026-08-28T15:03:02Z", "2026-08-28T15:03:02+00:00")]
    [InlineData("2026-08-28T15:03:02+02:00", "2026-08-28T15:03:02+02:00")]
    public void ParseUkTime_AddsTheUkOffsetInForceUnlessTheTimeHasOne(string value, string expected)
    {
        LuisExportMapper.ParseUkTime(value).ShouldBe(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
        LuisExportMapper.ParseUkTime(value)!.Value.Offset.ShouldBe(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture).Offset);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a date")]
    public void ParseUkTime_WhenMissingOrUnreadable_IsNull(string? value)
    {
        LuisExportMapper.ParseUkTime(value).ShouldBeNull();
    }
}
