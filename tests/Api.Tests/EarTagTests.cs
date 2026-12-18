// <copyright file="EarTagTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Defra.Livestock.Api.Data.Entities;

public class EarTagTests
{
    private const string Tag = "UK123456700001";
    private const string Cph = "12/345/6789";

    private static readonly (EarTagStatus From, string Action, EarTagStatus To)[] Transitions =
    [
        (EarTagStatus.New, "use", EarTagStatus.Used),
        (EarTagStatus.New, "cancel", EarTagStatus.Cancelled),
        (EarTagStatus.Cancelled, "reinstate", EarTagStatus.New),
        (EarTagStatus.Used, "death", EarTagStatus.Dead),
        (EarTagStatus.Dead, "resurrect", EarTagStatus.Used),
    ];

    public static TheoryData<EarTagStatus, string, EarTagStatus> AllowedTransitions =>
        new(Transitions.Select(t => (t.From, t.Action, t.To)));

    // Every (status, action) pair that is not an allowed transition.
    public static TheoryData<EarTagStatus, string> RefusedTransitions =>
        new(
            from status in Enum.GetValues<EarTagStatus>()
            from action in Transitions.Select(t => t.Action)
            where !Transitions.Any(t => t.From == status && t.Action == action)
            select (status, action));

    [Fact]
    public void Constructor_NormalisesTheTagAndStartsNew()
    {
        var earTag = new EarTag(" uk 123456 700001 ", Cph);

        Assert.Equal(0, earTag.Id); // assigned by the database when the tag is saved
        Assert.Equal(Tag, earTag.Tag);
        Assert.Equal(Cph, earTag.Cph);
        Assert.Equal(EarTagStatus.New, earTag.Status);
        Assert.Equal(0, earTag.ReprintCount);
        Assert.True(earTag.IsAvailable);
    }

    [Theory]
    [InlineData("", Cph)]
    [InlineData(Tag, " ")]
    public void Constructor_WithMissingValues_Throws(string tag, string cph)
    {
        Assert.ThrowsAny<ArgumentException>(() => new EarTag(tag, cph));
    }

    [Fact]
    public void Constructor_WithUnknownStatus_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new EarTag(Tag, Cph, (EarTagStatus)99));
    }

    [Theory]
    [InlineData(EarTagStatus.New, true)]
    [InlineData(EarTagStatus.Used, false)]
    [InlineData(EarTagStatus.Cancelled, false)]
    [InlineData(EarTagStatus.Dead, false)]
    public void IsAvailable_IsTrueOnlyForNewTags(EarTagStatus status, bool expected)
    {
        Assert.Equal(expected, new EarTag(Tag, Cph, status).IsAvailable);
    }

    [Theory]
    [MemberData(nameof(AllowedTransitions))]
    public void AllowedTransition_ChangesTheStatusAndRecordsWhoBy(EarTagStatus from, string action, EarTagStatus to)
    {
        var earTag = new EarTag(Tag, Cph, from);

        Apply(earTag, action, " a reason ", " keeper ");

        Assert.Equal(to, earTag.Status);
        Assert.Equal("keeper", earTag.StatusChangedBy);
    }

    [Theory]
    [MemberData(nameof(RefusedTransitions))]
    public void RefusedTransition_ThrowsAndLeavesTheTagUnchanged(EarTagStatus from, string action)
    {
        var earTag = new EarTag(Tag, Cph, from);

        var ex = Assert.Throws<EarTagTransitionException>(() => Apply(earTag, action, "a reason", "keeper"));

        Assert.Equal(from, earTag.Status);
        Assert.Null(earTag.StatusChangedBy);
        Assert.Equal(from, ex.Status);
        Assert.Contains(Tag, ex.Message, StringComparison.Ordinal);
        Assert.Contains(from.ToCode(), ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MarkUsed_DoesNotKeepAReason()
    {
        var earTag = new EarTag(Tag, Cph);
        earTag.Cancel("Lost", "keeper");
        earTag.Reinstate("Cancelled in error", "officer");

        earTag.MarkUsed("keeper");

        Assert.Null(earTag.StatusReason);
    }

    [Fact]
    public void Cancel_RecordsTheTrimmedReason()
    {
        var earTag = new EarTag(Tag, Cph);

        earTag.Cancel(" Lost ", "keeper");

        Assert.Equal("Lost", earTag.StatusReason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Cancel_WithoutAReason_Throws(string reason)
    {
        var earTag = new EarTag(Tag, Cph);

        Assert.ThrowsAny<ArgumentException>(() => earTag.Cancel(reason, "keeper"));
        Assert.Equal(EarTagStatus.New, earTag.Status);
    }

    [Fact]
    public void Reinstate_MakesACancelledTagAvailableAgain()
    {
        var earTag = new EarTag(Tag, Cph);
        earTag.Cancel("Lost", "keeper");

        earTag.Reinstate(null, "officer");

        Assert.Equal(EarTagStatus.New, earTag.Status);
        Assert.True(earTag.IsAvailable);
        Assert.Null(earTag.StatusReason);
    }

    [Fact]
    public void DeathThenResurrection_PutsTheTagBackInUse()
    {
        var earTag = new EarTag(Tag, Cph, EarTagStatus.Used);

        earTag.RecordDeath(null, "keeper");
        earTag.Resurrect("Found alive", "officer");

        Assert.Equal(EarTagStatus.Used, earTag.Status);
        Assert.Equal("Found alive", earTag.StatusReason);
        Assert.Equal("officer", earTag.StatusChangedBy);
    }

    [Theory]
    [InlineData("use")]
    [InlineData("cancel")]
    [InlineData("reinstate")]
    [InlineData("death")]
    [InlineData("resurrect")]
    public void Transitions_WithoutChangedBy_Throw(string action)
    {
        var from = Transitions.Single(t => t.Action == action).From;
        var earTag = new EarTag(Tag, Cph, from);

        Assert.ThrowsAny<ArgumentException>(() => Apply(earTag, action, "a reason", " "));
        Assert.Equal(from, earTag.Status);
    }

    [Fact]
    public void RecordReplica_OnAUsedTag_CountsTheReprintWithoutChangingTheStatus()
    {
        var earTag = new EarTag(Tag, Cph, EarTagStatus.Used);

        earTag.RecordReplica();
        earTag.RecordReplica();

        Assert.Equal(2, earTag.ReprintCount);
        Assert.Equal(EarTagStatus.Used, earTag.Status);
        Assert.Null(earTag.StatusChangedBy);
    }

    [Theory]
    [InlineData(EarTagStatus.New)]
    [InlineData(EarTagStatus.Cancelled)]
    [InlineData(EarTagStatus.Dead)]
    public void RecordReplica_OnATagThatIsNotUsed_Throws(EarTagStatus status)
    {
        var earTag = new EarTag(Tag, Cph, status);

        Assert.Throws<EarTagTransitionException>(earTag.RecordReplica);
        Assert.Equal(0, earTag.ReprintCount);
    }

    [Theory]
    [InlineData("used", true, EarTagStatus.Used)]
    [InlineData("CANCELLED", true, EarTagStatus.Cancelled)]
    [InlineData(" Dead ", true, EarTagStatus.Dead)]
    [InlineData("cancel", false, default(EarTagStatus))]
    [InlineData("available", false, default(EarTagStatus))]
    [InlineData("3", false, default(EarTagStatus))]
    [InlineData("", false, default(EarTagStatus))]
    [InlineData(null, false, default(EarTagStatus))]
    public void StatusCodes_TryParse_AcceptsOnlyStatusNames(string? code, bool parsed, EarTagStatus expected)
    {
        Assert.Equal(parsed, EarTagStatusCodes.TryParse(code, out var status));
        Assert.Equal(expected, status);
    }

    private static void Apply(EarTag earTag, string action, string reason, string changedBy)
    {
        switch (action)
        {
            case "use": earTag.MarkUsed(changedBy); break;
            case "cancel": earTag.Cancel(reason, changedBy); break;
            case "reinstate": earTag.Reinstate(reason, changedBy); break;
            case "death": earTag.RecordDeath(reason, changedBy); break;
            case "resurrect": earTag.Resurrect(reason, changedBy); break;
            default: throw new ArgumentOutOfRangeException(nameof(action), action, null);
        }
    }
}
