// <copyright file="CattleFilterTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Defra.Livestock.Api.Models;
using Defra.Livestock.Api.Models.Responses;

public class CattleFilterTests
{
    private static readonly CattleResponse Angus = new()
    {
        EarTag = "UK200000000001",
        Sex = "Female",
        Breed = "Aberdeen Angus",
        BreedCode = "AA",
        BreedName = "Aberdeen Angus",
        Status = "Alive",
    };

    [Fact]
    public void EmptyFilterMatchesEverything()
    {
        var filter = new CattleFilter();

        filter.IsEmpty.ShouldBeTrue();
        filter.Matches(Angus).ShouldBeTrue();
    }

    [Theory]
    [InlineData("UK200000000001", true)]
    [InlineData("uk 2000 0000 0001", true)]
    [InlineData("0001", true)]
    [InlineData("UK300", false)]
    public void EarTagMatchesIgnoringCaseAndSpaces(string earTag, bool expected)
    {
        new CattleFilter(EarTag: earTag).Matches(Angus).ShouldBe(expected);
    }

    [Theory]
    [InlineData("AA", true)]
    [InlineData("aa", true)]
    [InlineData("aberdeen angus", true)]
    [InlineData("Hereford", false)]
    public void BreedMatchesCodeOrNameIgnoringCase(string breed, bool expected)
    {
        new CattleFilter(Breed: breed).Matches(Angus).ShouldBe(expected);
    }

    [Theory]
    [InlineData("female", true)]
    [InlineData("FEMALE", true)]
    [InlineData("male", false)]
    public void SexMatchesIgnoringCase(string sex, bool expected)
    {
        new CattleFilter(Sex: sex).Matches(Angus).ShouldBe(expected);
    }

    [Fact]
    public void AllSuppliedFiltersMustMatch()
    {
        new CattleFilter("UK2000", "AA", "female").Matches(Angus).ShouldBeTrue();
        new CattleFilter("UK2000", "AA", "male").Matches(Angus).ShouldBeFalse();
    }
}
