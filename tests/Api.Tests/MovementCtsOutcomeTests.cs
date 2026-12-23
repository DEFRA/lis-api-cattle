// <copyright file="MovementCtsOutcomeTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using System.Globalization;
using Defra.Livestock.Api.Data.Entities;

public class MovementCtsOutcomeTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.Parse("2026-12-10T10:00:00Z", CultureInfo.InvariantCulture);
    private static readonly DateOnly Moved = new(2026, 11, 1);

    [Fact]
    public void RecordCtsOutcome_ChangesOnlyTheSideTheBundleReported()
    {
        var seller = StoredEntities.Submission(1);
        var buyer = StoredEntities.Submission(2, "20/202/2020");
        var journey = Movement.ReportedOff(StoredEntities.Animal(1), MovementReasons.Move, "10/081/1234", Moved, seller, "seller", At);
        journey.ConfirmOn("20/202/2020", Moved, buyer, "buyer", At);

        journey.RecordCtsOutcome(buyer.Id, CtsStatuses.Rejected, "CTWS014: Invalid Breed", At.AddMinutes(1)).ShouldBeTrue();

        journey.OffCtsStatus.ShouldBe(CtsStatuses.Pending);
        journey.OffCtsError.ShouldBeNull();
        journey.OnCtsStatus.ShouldBe(CtsStatuses.Rejected);
        journey.OnCtsError.ShouldBe("CTWS014: Invalid Breed");
        journey.UpdatedAt.ShouldBe(At.AddMinutes(1));
    }

    [Fact]
    public void RecordCtsOutcome_KeepsTheErrorOnlyForARejectionOrFailure()
    {
        var submission = StoredEntities.Submission(1);
        var journey = Movement.ReportedOff(StoredEntities.Animal(1), MovementReasons.Move, "10/081/1234", Moved, submission, "seller", At);

        journey.RecordCtsOutcome(submission.Id, CtsStatuses.Accepted, "ignored", At);

        journey.OffCtsStatus.ShouldBe(CtsStatuses.Accepted);
        journey.OffCtsError.ShouldBeNull();
    }

    [Fact]
    public void RecordCtsOutcome_RecordingTheSameOutcomeAgain_ChangesNothing()
    {
        var submission = StoredEntities.Submission(1);
        var journey = Movement.ReportedOff(StoredEntities.Animal(1), MovementReasons.Move, "10/081/1234", Moved, submission, "seller", At);
        journey.RecordCtsOutcome(submission.Id, CtsStatuses.Rejected, "CTWS014: Invalid Breed", At);

        journey.RecordCtsOutcome(submission.Id, CtsStatuses.Rejected, "CTWS014: Invalid Breed", At.AddMinutes(1)).ShouldBeFalse();
        journey.UpdatedAt.ShouldBe(At);
    }

    [Theory]
    [InlineData(CtsStatuses.Accepted)]
    [InlineData(CtsStatuses.Rejected)]
    [InlineData(CtsStatuses.Failed)]
    public void RecordCtsOutcome_NeverTakesAFinalAnswerBackToSent(string final)
    {
        var submission = StoredEntities.Submission(1);
        var journey = Movement.ReportedOff(StoredEntities.Animal(1), MovementReasons.Move, "10/081/1234", Moved, submission, "seller", At);
        journey.RecordCtsOutcome(submission.Id, final, "CTWS014: Invalid Breed", At);

        journey.RecordCtsOutcome(submission.Id, CtsStatuses.Sent, null, At.AddMinutes(1)).ShouldBeFalse();
        journey.OffCtsStatus.ShouldBe(final);
    }

    [Fact]
    public void RecordCtsOutcome_LeavesABirthJourneyAlone_BecauseABirthsAnswerGoesOnTheAnimal()
    {
        var registration = StoredEntities.Submission(1, type: SubmissionTypes.Registration);
        var birth = Movement.Birth(StoredEntities.Animal(1), "10/081/1234", new DateOnly(2026, 2, 1), registration, "registrar", At);

        birth.RecordCtsOutcome(registration.Id, CtsStatuses.Accepted, null, At).ShouldBeFalse();
        birth.OnCtsStatus.ShouldBeNull();
    }
}
