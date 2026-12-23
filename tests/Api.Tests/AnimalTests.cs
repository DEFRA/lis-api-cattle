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

        animal.Id.ShouldBe(0); // assigned by the database when the animal is saved
        animal.EarTag.ShouldBe("UK123456100001");
        animal.StatusId.ShouldBe(AnimalStatus.NewId);
        animal.Submission.ShouldBeSameAs(submission);
        animal.SubmissionAnimal.ShouldBeSameAs(submissionAnimal);
        animal.DateBirth.ShouldBe(new DateOnly(2026, 2, 1));
        animal.SexId.ShouldBe(Sex.FemaleId);
        animal.Breed.ShouldBeSameAs(breed);
        animal.BreedId.ShouldBe(1);
        animal.Relationships.Count.ShouldBe(3);
        (animal.GeneticDam?.RelatedEarTag, animal.GeneticDam?.RelatedName).ShouldBe(("UK123456000002", (string?)null));
        (animal.SurrogateDam?.RelatedEarTag).ShouldBe("UK123456000003");
        (animal.Sire?.RelatedEarTag, animal.Sire?.RelatedName).ShouldBe(("UK123456000010", "Example sire"));
        foreach (var r in animal.Relationships)
        {
            r.IsLinked.ShouldBeFalse();
        }

        animal.UpdatedAt.ShouldBeNull();
        animal.Errors.ShouldBeEmpty();
    }

    [Fact]
    public void Constructor_GivesTheAnimalOneCurrentIdentity_KnownByItsTagFromBirth_AndLinkedToTheIssuedTag()
    {
        var submissionAnimal = new Submission("REF-1003", "10/081/1234", "test user")
            .AddAnimal("UK 12 3456 100001", dateBirth: new DateOnly(2026, 2, 1));
        var issued = new EarTag("UK123456100001", "10/081/1234");

        var animal = new Animal(submissionAnimal, "UK123456100001", issuedTag: issued);

        var identity = animal.Identities.ShouldHaveSingleItem();
        animal.CurrentIdentity.ShouldBeSameAs(identity);
        identity.EarTag.ShouldBe(animal.EarTag);
        identity.IssuedTag.ShouldBeSameAs(issued);
        identity.IdentityTypeId.ShouldBe(IdentityType.UkId);
        identity.ValidFrom.ShouldBe(new DateOnly(2026, 2, 1));
        identity.ValidTo.ShouldBeNull();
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

        var identity = animal.Identities.ShouldHaveSingleItem();
        identity.IssuedTag.ShouldBeNull();
        identity.EarTagId.ShouldBeNull();
        identity.IdentityTypeId.ShouldBe(identityTypeId);
        identity.ValidFrom.ShouldBe(DateOnly.FromDateTime(animal.CreatedAt.UtcDateTime)); // no date of birth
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

        animal.Relationships.Count.ShouldBe(2);
        animal.GeneticDam.ShouldNotBeNull();
        animal.SurrogateDam.ShouldBeNull();
        (animal.Sire?.RelatedEarTag, animal.Sire?.RelatedName).ShouldBe(((string?)null, "AI bull"));
    }

    [Fact]
    public void Status_GoesNewProcessingActive_ThenBetweenActiveAndSuspendedAsOftenAsNeeded()
    {
        var animal = StoredEntities.Animal(1);
        animal.StatusId.ShouldBe(AnimalStatus.NewId);

        animal.StartProcessing("lis", At);
        animal.StatusId.ShouldBe(AnimalStatus.ProcessingId);
        animal.Activate("lis", At);
        animal.StatusId.ShouldBe(AnimalStatus.ActiveId);

        for (var i = 0; i < 2; i++)
        {
            animal.Suspend("TB test overdue", "officer", At);
            animal.StatusId.ShouldBe(AnimalStatus.SuspendedId);
            animal.Unsuspend("officer", At);
            animal.StatusId.ShouldBe(AnimalStatus.ActiveId);
        }

        animal.UpdatedAt.ShouldBe(At);
    }

    [Fact]
    public void Status_RecordsWhoGaveTheCurrentStatusAndWhy()
    {
        var animal = StoredEntities.Animal(1);
        animal.StatusChangedBy.ShouldBe("registrar"); // the submitter, for the status it was created in
        animal.StatusReason.ShouldBeNull();

        animal.StartProcessing("lis", At);
        animal.Activate("lis", At, reason: "passport issued");
        (animal.StatusChangedBy, animal.StatusReason).ShouldBe(("lis", "passport issued"));

        animal.Suspend("  TB test overdue ", " officer ", At);
        (animal.StatusChangedBy, animal.StatusReason).ShouldBe(("officer", "TB test overdue"));

        animal.Unsuspend("officer", At);
        (animal.StatusChangedBy, animal.StatusReason).ShouldBe(("officer", (string?)null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Suspend_NeedsAReason(string? reason)
    {
        var animal = AnimalIn(AnimalStatus.ActiveId);

        Should.Throw<ArgumentException>(() => animal.Suspend(reason!, "officer", At));
        animal.StatusId.ShouldBe(AnimalStatus.ActiveId);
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

        var refused = Should.Throw<AnimalStatusTransitionException>(() => Change(animal, change));

        refused.StatusId.ShouldBe(from);
        animal.StatusId.ShouldBe(from);
    }

    [Fact]
    public void RecordDeath_LeavesTheStatus_AndTheAnimalIsDeadFromItsDateOfDeath()
    {
        var animal = AnimalIn(AnimalStatus.ActiveId);
        animal.IsDead.ShouldBeFalse();

        animal.RecordDeath(new DateOnly(2026, 11, 20), At);

        animal.IsDead.ShouldBeTrue();
        animal.StatusId.ShouldBe(AnimalStatus.ActiveId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Constructor_RequiresAnEarTag(string? earTag)
    {
        var submissionAnimal = new Submission("REF-1003", "10/081/1234", "test user").AddAnimal(string.Empty);

        Should.Throw<ArgumentException>(() => new Animal(submissionAnimal, earTag!));
    }

    [Fact]
    public void Constructor_StartsWithACtsStatusOfPending()
    {
        NewAnimal().CtsStatus.ShouldBe(CtsStatuses.Pending);
    }

    [Fact]
    public void RecordCtsOutcome_WhenCtsAccepts_RecordsItOnceAndLeavesTheAnimalPending()
    {
        var animal = NewAnimal();

        animal.RecordCtsOutcome(CtsStatuses.Accepted, [], At).ShouldBeTrue();
        animal.CtsStatus.ShouldBe(CtsStatuses.Accepted);
        animal.StatusId.ShouldBe(AnimalStatus.NewId);
        animal.UpdatedAt.ShouldBe(At);

        animal.RecordCtsOutcome(CtsStatuses.Accepted, [], At.AddMinutes(1)).ShouldBeFalse();
        animal.UpdatedAt.ShouldBe(At);
    }

    [Fact]
    public void RecordCtsOutcome_WhenCtsRejects_AddsOneCtsErrorPerCodeAndLeavesTheAnimalPending()
    {
        var animal = NewAnimal();

        animal.RecordCtsOutcome(
            CtsStatuses.Rejected,
            [("CTWS014", "Invalid Breed Code"), ("CTWS003", "Missing Ear Tag"), ("CTWS014", "Invalid Breed Code")],
            At).ShouldBeTrue();

        animal.CtsStatus.ShouldBe(CtsStatuses.Rejected);
        animal.StatusId.ShouldBe(AnimalStatus.NewId);
        animal.UpdatedAt.ShouldBe(At);
        animal.Errors.Select(e => e.ErrorCode).Order(StringComparer.Ordinal).ShouldBe(["CTWS003", "CTWS014"]);
        foreach (var e in animal.Errors)
        {
            e.AnimalId.ShouldBe(animal.Id);
            e.Source.ShouldBe(Animal.CtsErrorSource);
            e.CreatedAt.ShouldBe(At);
        }
    }

    [Fact]
    public void RecordCtsOutcome_WhenTheSameRejectionIsRecordedAgain_ChangesNothing()
    {
        var animal = NewAnimal();
        animal.RecordCtsOutcome(CtsStatuses.Rejected, [("CTWS014", "Invalid Breed Code")], At);

        animal.RecordCtsOutcome(CtsStatuses.Rejected, [("CTWS014", "Invalid Breed Code")], At.AddMinutes(1)).ShouldBeFalse();

        animal.Errors.ShouldHaveSingleItem();
        animal.UpdatedAt.ShouldBe(At);
    }

    [Fact]
    public void RecordCtsOutcome_SkipsBlankCodesAndUsesTheCodeWhenTheTextIsBlank()
    {
        var animal = NewAnimal();

        animal.RecordCtsOutcome(CtsStatuses.Failed, [(string.Empty, "No code"), ("CTWS204", " ")], At);

        var error = animal.Errors.ShouldHaveSingleItem();
        error.ErrorCode.ShouldBe("CTWS204");
        error.ErrorText.ShouldBe("CTWS204");
    }

    [Theory]
    [InlineData(CtsStatuses.Accepted)]
    [InlineData(CtsStatuses.Rejected)]
    [InlineData(CtsStatuses.Failed)]
    public void RecordCtsOutcome_NeverTakesAFinalAnswerBackToSent(string final)
    {
        var animal = NewAnimal();
        animal.RecordCtsOutcome(final, [], At);

        animal.RecordCtsOutcome(CtsStatuses.Sent, [], At.AddMinutes(1)).ShouldBeFalse();

        animal.CtsStatus.ShouldBe(final);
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
