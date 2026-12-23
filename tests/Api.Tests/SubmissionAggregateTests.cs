// <copyright file="SubmissionAggregateTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Defra.Livestock.Api.Data.Entities;

public class SubmissionAggregateTests
{
    [Fact]
    public void Constructor_WithValidArguments_InitializesSubmission()
    {
        var submission = new Submission("CLIENT-123", "12/345/6789", "tester");

        submission.Reference.ShouldNotBe(Guid.Empty);
        submission.Id.ShouldBe(0); // assigned by the database when the submission is saved
        submission.ClientReference.ShouldBe("CLIENT-123");
        submission.CountyParishHolding.ShouldBe("12/345/6789");
        submission.SubmittedBy.ShouldBe("tester");
        submission.Status.ShouldBe(Statuses.Submitted);
        (submission.CreatedAt <= DateTimeOffset.UtcNow).ShouldBeTrue();
        submission.Animals.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("", "12/345/6789", "tester", Statuses.Submitted)]
    [InlineData("CLIENT-123", "", "tester", Statuses.Submitted)]
    [InlineData("CLIENT-123", "12/345/6789", "", Statuses.Submitted)]
    [InlineData("CLIENT-123", "12/345/6789", "tester", "")]
    public void Constructor_WithInvalidArguments_ThrowsArgumentException(string clientRef, string cph, string submittedBy, string status)
    {
        Should.Throw<ArgumentException>(() => new Submission(clientRef, cph, submittedBy, status));
    }

    [Fact]
    public void AddAnimal_AddsAnimalToSubmissionAndEnforcesAggregateConsistency()
    {
        var submission = new Submission("CLIENT-123", "12/345/6789", "tester");
        var animal = submission.AddAnimal(
            earTag: "UK123456700001",
            status: Statuses.Submitted,
            dateBirth: new DateOnly(2025, 1, 1),
            sex: "M",
            breed: "Angus");

        submission.Animals.ShouldHaveSingleItem();
        animal.Submission.ShouldBeSameAs(submission);
        animal.EarTag.ShouldBe("UK123456700001");
        animal.Status.ShouldBe(Statuses.Submitted);
        animal.DateBirth.ShouldBe(new DateOnly(2025, 1, 1));
        animal.Sex.ShouldBe("M");
        animal.Breed.ShouldBe("Angus");
    }

    [Fact]
    public void AddError_AddsErrorToAnimal()
    {
        var submission = new Submission("CLIENT-123", "12/345/6789", "tester");
        var animal = submission.AddAnimal("UK123456700001");
        var error = animal.AddError("ERR001", "Invalid ear tag check digit");

        animal.Errors.ShouldHaveSingleItem();
        error.AnimalId.ShouldBe(animal.Id);
        error.ErrorCode.ShouldBe("ERR001");
        error.ErrorText.ShouldBe("Invalid ear tag check digit");
    }

    [Fact]
    public void UpdateStatus_UpdatesStatusCorrectly()
    {
        var submission = new Submission("CLIENT-123", "12/345/6789", "tester");
        submission.UpdateStatus(Statuses.Processing);
        submission.Status.ShouldBe(Statuses.Processing);

        var animal = submission.AddAnimal("UK123456700001");
        animal.UpdateStatus(Statuses.Complete);
        animal.Status.ShouldBe(Statuses.Complete);
    }

    [Fact]
    public void MarkMethods_UpdateStatusCorrectly()
    {
        var submission = new Submission("CLIENT-123", "12/345/6789", "tester");
        submission.MarkAsProcessing();
        submission.Status.ShouldBe(Statuses.Processing);

        submission.MarkAsError();
        submission.Status.ShouldBe(Statuses.Error);

        submission.MarkAsComplete();
        submission.Status.ShouldBe(Statuses.Complete);

        var animal = submission.AddAnimal("UK123456700001");
        animal.MarkAsProcessing();
        animal.Status.ShouldBe(Statuses.Processing);

        animal.MarkAsError("ERR01", "Some error");
        animal.Status.ShouldBe(Statuses.Error);
        animal.Errors.ShouldHaveSingleItem();

        animal.MarkAsComplete();
        animal.Status.ShouldBe(Statuses.Complete);
        animal.Errors.ShouldBeEmpty();
    }

    [Fact]
    public void RefreshStatusFromAnimals_ComputesCorrectStatus()
    {
        var submission = new Submission("CLIENT-123", "12/345/6789", "tester");
        var animal1 = submission.AddAnimal("UK001", status: Statuses.Complete);
        var animal2 = submission.AddAnimal("UK002", status: Statuses.Complete);

        submission.RefreshStatusFromAnimals();
        submission.Status.ShouldBe(Statuses.Complete);

        animal2.MarkAsProcessing();
        submission.RefreshStatusFromAnimals();
        submission.Status.ShouldBe(Statuses.Processing);

        animal1.MarkAsError("ERR", Statuses.Error);
        submission.RefreshStatusFromAnimals();
        submission.Status.ShouldBe(Statuses.Error);
    }
}
