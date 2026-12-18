// <copyright file="AnimalTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using System.Globalization;
using Defra.Livestock.Api.Data.Entities;

public class AnimalTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.Parse("2026-11-26T10:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public void Constructor_CreatesAPendingRecordWithTheDetailsReceivedAndLinksItToItsSubmission()
    {
        var submission = new Submission("REF-1003", "10/081/1234", "test user");
        var submissionAnimal = submission.AddAnimal(
            earTag: "UK 12 3456 100001",
            dateBirth: new DateOnly(2026, 2, 1),
            sex: "female",
            breed: "AA",
            damType: "surrogate",
            damGeneticEarTag: "UK 12 3456 000002",
            damSurrogateEarTag: "UK 12 3456 000003",
            sireEarTag: "UK 12 3456 000010",
            sireName: "Example sire");

        var breed = new Breed(1, "AA", "Aberdeen Angus");
        var animal = new Animal(submissionAnimal, "UK123456100001", breed, Sex.FemaleId);

        Assert.Equal(0, animal.Id); // assigned by the database when the animal is saved
        Assert.Equal("UK123456100001", animal.EarTag);
        Assert.Equal(AnimalStatus.NewId, animal.StatusId);
        Assert.Same(submission, animal.Submission);
        Assert.Same(submissionAnimal, animal.SubmissionAnimal);
        Assert.Equal(new DateOnly(2026, 2, 1), animal.DateBirth);
        Assert.Equal(Sex.FemaleId, animal.SexId);
        Assert.Same(breed, animal.Breed);
        Assert.Equal(1, animal.BreedId);
        Assert.Equal(3, animal.Relationships.Count);
        Assert.Equal(("UK123456000002", (string?)null), (animal.GeneticDam?.RelatedEarTag, animal.GeneticDam?.RelatedName));
        Assert.Equal("UK123456000003", animal.SurrogateDam?.RelatedEarTag);
        Assert.Equal(("UK123456000010", "Example sire"), (animal.Sire?.RelatedEarTag, animal.Sire?.RelatedName));
        Assert.All(animal.Relationships, r => Assert.False(r.IsLinked));
        Assert.Null(animal.UpdatedAt);
        Assert.Empty(animal.Errors);
    }

    [Fact]
    public void Constructor_GivesTheAnimalOneCurrentIdentity_KnownByItsTagFromBirth_AndLinkedToTheIssuedTag()
    {
        var submissionAnimal = new Submission("REF-1003", "10/081/1234", "test user")
            .AddAnimal("UK 12 3456 100001", dateBirth: new DateOnly(2026, 2, 1));
        var issued = new EarTag("UK123456100001", "10/081/1234");

        var animal = new Animal(submissionAnimal, "UK123456100001", issuedTag: issued);

        var identity = Assert.Single(animal.Identities);
        Assert.Same(identity, animal.CurrentIdentity);
        Assert.Equal(animal.EarTag, identity.EarTag);
        Assert.Same(issued, identity.IssuedTag);
        Assert.Equal(IdentityType.UkId, identity.IdentityTypeId);
        Assert.Equal(new DateOnly(2026, 2, 1), identity.ValidFrom);
        Assert.Null(identity.ValidTo);
    }

    [Theory]
    [InlineData("UK123456100001", IdentityType.UkId)]
    [InlineData("UK A1213 00003", IdentityType.UkId)]
    [InlineData("IE123456789012", IdentityType.ForeignId)]
    [InlineData("FR1234567890", IdentityType.ForeignId)]
    public void Constructor_RecordsATagLisDidNotIssueUnlinked_WithItsKind(string earTag, short identityTypeId)
    {
        var submissionAnimal = new Submission("REF-1003", "10/081/1234", "test user").AddAnimal(earTag);

        var animal = new Animal(submissionAnimal, earTag);

        var identity = Assert.Single(animal.Identities);
        Assert.Null(identity.IssuedTag);
        Assert.Null(identity.EarTagId);
        Assert.Equal(identityTypeId, identity.IdentityTypeId);
        Assert.Equal(DateOnly.FromDateTime(animal.CreatedAt.UtcDateTime), identity.ValidFrom); // no date of birth
    }

    [Fact]
    public void Constructor_RecordsOnlyTheParentsDeclared_AndASireGivenByNameAlone()
    {
        var submissionAnimal = new Submission("REF-1003", "10/081/1234", "test user").AddAnimal(
            earTag: "UK 12 3456 100001",
            damGeneticEarTag: "UK 12 3456 000002",
            damSurrogateEarTag: " ",
            sireName: "AI bull");

        var animal = new Animal(submissionAnimal, "UK123456100001");

        Assert.Equal(2, animal.Relationships.Count);
        Assert.NotNull(animal.GeneticDam);
        Assert.Null(animal.SurrogateDam);
        Assert.Equal(((string?)null, "AI bull"), (animal.Sire?.RelatedEarTag, animal.Sire?.RelatedName));
    }

    [Fact]
    public void Status_GoesNewProcessingActive_ThenBetweenActiveAndSuspendedAsOftenAsNeeded()
    {
        var animal = StoredEntities.Animal(1);
        Assert.Equal(AnimalStatus.NewId, animal.StatusId);

        animal.StartProcessing("lis", At);
        Assert.Equal(AnimalStatus.ProcessingId, animal.StatusId);
        animal.Activate("lis", At);
        Assert.Equal(AnimalStatus.ActiveId, animal.StatusId);

        for (var i = 0; i < 2; i++)
        {
            animal.Suspend("TB test overdue", "officer", At);
            Assert.Equal(AnimalStatus.SuspendedId, animal.StatusId);
            animal.Unsuspend("officer", At);
            Assert.Equal(AnimalStatus.ActiveId, animal.StatusId);
        }

        Assert.Equal(At, animal.UpdatedAt);
    }

    [Fact]
    public void Status_RecordsWhoGaveTheCurrentStatusAndWhy()
    {
        var animal = StoredEntities.Animal(1);
        Assert.Equal("registrar", animal.StatusChangedBy); // the submitter, for the status it was created in
        Assert.Null(animal.StatusReason);

        animal.StartProcessing("lis", At);
        animal.Activate("lis", At, reason: "passport issued");
        Assert.Equal(("lis", "passport issued"), (animal.StatusChangedBy, animal.StatusReason));

        animal.Suspend("  TB test overdue ", " officer ", At);
        Assert.Equal(("officer", "TB test overdue"), (animal.StatusChangedBy, animal.StatusReason));

        animal.Unsuspend("officer", At);
        Assert.Equal(("officer", (string?)null), (animal.StatusChangedBy, animal.StatusReason));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Suspend_NeedsAReason(string? reason)
    {
        var animal = AnimalIn(AnimalStatus.ActiveId);

        Assert.ThrowsAny<ArgumentException>(() => animal.Suspend(reason!, "officer", At));
        Assert.Equal(AnimalStatus.ActiveId, animal.StatusId);
    }

    [Theory]
    [InlineData(AnimalStatus.NewId, "activate")]
    [InlineData(AnimalStatus.NewId, "suspend")]
    [InlineData(AnimalStatus.NewId, "unsuspend")]
    [InlineData(AnimalStatus.ProcessingId, "process")]
    [InlineData(AnimalStatus.ProcessingId, "suspend")]
    [InlineData(AnimalStatus.ProcessingId, "unsuspend")]
    [InlineData(AnimalStatus.ActiveId, "process")]
    [InlineData(AnimalStatus.ActiveId, "activate")]
    [InlineData(AnimalStatus.ActiveId, "unsuspend")]
    [InlineData(AnimalStatus.SuspendedId, "process")]
    [InlineData(AnimalStatus.SuspendedId, "activate")]
    [InlineData(AnimalStatus.SuspendedId, "suspend")]
    public void Status_RefusesAnyOtherChange_AndLeavesTheStatusAsItWas(short from, string change)
    {
        var animal = AnimalIn(from);

        var refused = Assert.Throws<AnimalStatusTransitionException>(() => Change(animal, change));

        Assert.Equal(from, refused.StatusId);
        Assert.Equal(from, animal.StatusId);
    }

    [Fact]
    public void RecordDeath_LeavesTheStatus_AndTheAnimalIsDeadFromItsDateOfDeath()
    {
        var animal = AnimalIn(AnimalStatus.ActiveId);
        Assert.False(animal.IsDead);

        animal.RecordDeath(new DateOnly(2026, 11, 20), At);

        Assert.True(animal.IsDead);
        Assert.Equal(AnimalStatus.ActiveId, animal.StatusId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Constructor_RequiresAnEarTag(string? earTag)
    {
        var submissionAnimal = new Submission("REF-1003", "10/081/1234", "test user").AddAnimal(string.Empty);

        Assert.ThrowsAny<ArgumentException>(() => new Animal(submissionAnimal, earTag!));
    }

    [Fact]
    public void Constructor_StartsWithACtsStatusOfPending()
    {
        Assert.Equal(CtsStatuses.Pending, NewAnimal().CtsStatus);
    }

    [Fact]
    public void RecordCtsOutcome_WhenCtsAccepts_RecordsItOnceAndLeavesTheAnimalPending()
    {
        var animal = NewAnimal();

        Assert.True(animal.RecordCtsOutcome(CtsStatuses.Accepted, [], At));
        Assert.Equal(CtsStatuses.Accepted, animal.CtsStatus);
        Assert.Equal(AnimalStatus.NewId, animal.StatusId);
        Assert.Equal(At, animal.UpdatedAt);

        Assert.False(animal.RecordCtsOutcome(CtsStatuses.Accepted, [], At.AddMinutes(1)));
        Assert.Equal(At, animal.UpdatedAt);
    }

    [Fact]
    public void RecordCtsOutcome_WhenCtsRejects_AddsOneCtsErrorPerCodeAndLeavesTheAnimalPending()
    {
        var animal = NewAnimal();

        Assert.True(animal.RecordCtsOutcome(
            CtsStatuses.Rejected,
            [("CTWS014", "Invalid Breed Code"), ("CTWS003", "Missing Ear Tag"), ("CTWS014", "Invalid Breed Code")],
            At));

        Assert.Equal(CtsStatuses.Rejected, animal.CtsStatus);
        Assert.Equal(AnimalStatus.NewId, animal.StatusId);
        Assert.Equal(At, animal.UpdatedAt);
        Assert.Equal(["CTWS003", "CTWS014"], animal.Errors.Select(e => e.ErrorCode).Order(StringComparer.Ordinal));
        Assert.All(animal.Errors, e =>
        {
            Assert.Equal(animal.Id, e.AnimalId);
            Assert.Equal(Animal.CtsErrorSource, e.Source);
            Assert.Equal(At, e.CreatedAt);
        });
    }

    [Fact]
    public void RecordCtsOutcome_WhenTheSameRejectionIsRecordedAgain_ChangesNothing()
    {
        var animal = NewAnimal();
        animal.RecordCtsOutcome(CtsStatuses.Rejected, [("CTWS014", "Invalid Breed Code")], At);

        Assert.False(animal.RecordCtsOutcome(CtsStatuses.Rejected, [("CTWS014", "Invalid Breed Code")], At.AddMinutes(1)));

        Assert.Single(animal.Errors);
        Assert.Equal(At, animal.UpdatedAt);
    }

    [Fact]
    public void RecordCtsOutcome_SkipsBlankCodesAndUsesTheCodeWhenTheTextIsBlank()
    {
        var animal = NewAnimal();

        animal.RecordCtsOutcome(CtsStatuses.Failed, [(string.Empty, "No code"), ("CTWS204", " ")], At);

        var error = Assert.Single(animal.Errors);
        Assert.Equal("CTWS204", error.ErrorCode);
        Assert.Equal("CTWS204", error.ErrorText);
    }

    [Theory]
    [InlineData(CtsStatuses.Accepted)]
    [InlineData(CtsStatuses.Rejected)]
    [InlineData(CtsStatuses.Failed)]
    public void RecordCtsOutcome_NeverTakesAFinalAnswerBackToSent(string final)
    {
        var animal = NewAnimal();
        animal.RecordCtsOutcome(final, [], At);

        Assert.False(animal.RecordCtsOutcome(CtsStatuses.Sent, [], At.AddMinutes(1)));

        Assert.Equal(final, animal.CtsStatus);
    }

    private static Animal NewAnimal()
    {
        var submissionAnimal = new Submission("REF-1003", "10/081/1234", "test user").AddAnimal("UK123456100001");
        return new Animal(submissionAnimal, "UK123456100001");
    }

    private static Animal AnimalIn(short statusId)
    {
        var animal = StoredEntities.Animal(1);
        string[] path = statusId switch
        {
            AnimalStatus.ProcessingId => ["process"],
            AnimalStatus.ActiveId => ["process", "activate"],
            AnimalStatus.SuspendedId => ["process", "activate", "suspend"],
            _ => [],
        };
        foreach (var change in path)
        {
            Change(animal, change);
        }

        return animal;
    }

    private static void Change(Animal animal, string change)
    {
        switch (change)
        {
            case "process": animal.StartProcessing("lis", At); break;
            case "activate": animal.Activate("lis", At); break;
            case "suspend": animal.Suspend("TB test overdue", "officer", At); break;
            case "unsuspend": animal.Unsuspend("officer", At); break;
            default: throw new ArgumentOutOfRangeException(nameof(change));
        }
    }
}
