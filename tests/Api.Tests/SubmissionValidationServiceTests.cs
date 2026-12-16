// <copyright file="SubmissionValidationServiceTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Interfaces;
using Defra.Livestock.Api.Models;
using Defra.Livestock.Api.Models.Responses;
using Defra.Livestock.Api.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

public class SubmissionValidationServiceTests
{
    private readonly Mock<ICattleService> mockCattleService = new();
    private readonly SubmissionValidationOptions options = new()
    {
        MinDamAgeInMonths = 15,
        MaxDamAgeInYears = 20,
        MinCalvingIntervalDays = 240,
        MaxApplicationLateDays = 27,
    };

    [Fact]
    public async Task ValidateSubmissionAsync_ValidAnimal_MarksAsCompleteAndReturnsValid()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_ValidAnimal_MarksAsCompleteAndReturnsValid));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            earTag: "UK123456789012",
            dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)),
            sex: "F",
            breed: "LIM",
            damType: "Genetic",
            damGeneticEarTag: "UK987654321098",
            sireEarTag: "UK111111222222");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.True(result.IsValid);
        Assert.Equal(Statuses.Complete, result.Status);
        Assert.Equal(0, result.ErrorCount);
        Assert.Equal(Statuses.Complete, animal.Status);
        Assert.Empty(animal.Errors);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_MissingEarTag_TriggersCTWS003()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_MissingEarTag_TriggersCTWS003));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            earTag: "   ",
            dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)));

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Equal(Statuses.Error, submission.Status);
        Assert.Equal(Statuses.Error, animal.Status);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws003);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_InvalidEarTagFormat_TriggersCTWS004()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_InvalidEarTagFormat_TriggersCTWS004));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            earTag: "INVALID_TAG_FORMAT",
            dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)));

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Equal(Statuses.Error, animal.Status);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws004);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_BirthDateInFuture_TriggersCTWS023()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_BirthDateInFuture_TriggersCTWS023));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            earTag: "UK123456789012",
            dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)));

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws023);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_ApplicationIsLate_TriggersCTWS203()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_ApplicationIsLate_TriggersCTWS203));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            earTag: "UK123456789012",
            dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-40)));

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws203);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_DuplicateEarTagInFile_TriggersCTWS204()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_DuplicateEarTagInFile_TriggersCTWS204));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal1 = submission.AddAnimal("UK123456789012", dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)));
        var animal2 = submission.AddAnimal("UK123456789012", dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)));

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal1.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws204);
        Assert.Contains(animal2.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws204);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_GeneticDamMatchesAnimalEarTag_TriggersCTWS034()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_GeneticDamMatchesAnimalEarTag_TriggersCTWS034));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            earTag: "UK123456789012",
            dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)),
            damGeneticEarTag: "UK123456789012");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws034);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_SurrogateDamMatchesAnimalEarTag_TriggersCTWS042()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_SurrogateDamMatchesAnimalEarTag_TriggersCTWS042));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            earTag: "UK123456789012",
            dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)),
            damSurrogateEarTag: "UK123456789012");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws042);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_SurrogateAndGeneticDamTagsMatch_TriggersCTWS043()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_SurrogateAndGeneticDamTagsMatch_TriggersCTWS043));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            earTag: "UK123456789012",
            dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)),
            damGeneticEarTag: "UK987654321098",
            damSurrogateEarTag: "UK987654321098");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws043);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_InvalidSireEarTag_TriggersCTWS044()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_InvalidSireEarTag_TriggersCTWS044));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            earTag: "UK123456789012",
            dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)),
            sireEarTag: "INVALID_SIRE_TAG");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws044);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_SireAndAnimalEarTagsMatch_TriggersCTWS050()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_SireAndAnimalEarTagsMatch_TriggersCTWS050));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            earTag: "UK123456789012",
            dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)),
            sireEarTag: "UK123456789012");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws050);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_SireAndGeneticDamMatch_TriggersCTWS051()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_SireAndGeneticDamMatch_TriggersCTWS051));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            earTag: "UK123456789012",
            dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)),
            damGeneticEarTag: "UK999999888888",
            sireEarTag: "UK999999888888");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws051);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_SireAndSurrogateDamMatch_TriggersCTWS052()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_SireAndSurrogateDamMatch_TriggersCTWS052));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            earTag: "UK123456789012",
            dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)),
            damSurrogateEarTag: "UK999999888888",
            sireEarTag: "UK999999888888");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws052);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_InvalidBirthLocation_TriggersCTWS079()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_InvalidBirthLocation_TriggersCTWS079));

        var submission = new Submission("REF1", "INVALID_CPH", "USER1");
        var animal = submission.AddAnimal("UK123456789012", dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)));

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws079);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_EarTagOfAnAnimalOnTheHolding_TriggersCTWS192()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_EarTagOfAnAnimalOnTheHolding_TriggersCTWS192));

        mockCattleService.Setup(c => c.GetCattleForHoldingAsync("12/345/6789", It.IsAny<CattleFilter?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new CattleResponse
                {
                    EarTag = "UK123456789012",
                    Sex = "F",
                },
            ]);

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal("UK123456789012", dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)));

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws192);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_DamTooYoung_TriggersCTWS202()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_DamTooYoung_TriggersCTWS202));

        var calfBirthDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10));
        var damBirthDate = calfBirthDate.AddMonths(-12); // Dam is 12 months old (< 15 months)

        mockCattleService.Setup(c => c.GetCattleForHoldingAsync("12/345/6789", It.IsAny<CattleFilter?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new CattleResponse
                {
                    EarTag = "UK999999888888",
                    Sex = "F",
                    DateBirth = damBirthDate,
                },
            ]);

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            earTag: "UK123456789012",
            dateBirth: calfBirthDate,
            damGeneticEarTag: "UK999999888888");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws202);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_DamTooOld_TriggersCTWS202()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_DamTooOld_TriggersCTWS202));

        var calfBirthDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10));
        var damBirthDate = calfBirthDate.AddYears(-22); // Dam is 22 years old (> 20 years)

        mockCattleService.Setup(c => c.GetCattleForHoldingAsync("12/345/6789", It.IsAny<CattleFilter?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new CattleResponse
                {
                    EarTag = "UK999999888888",
                    Sex = "F",
                    DateBirth = damBirthDate,
                },
            ]);

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            earTag: "UK123456789012",
            dateBirth: calfBirthDate,
            damGeneticEarTag: "UK999999888888");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws202);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_DamCalvedWithinCalvingInterval_TriggersCTWS200()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_DamCalvedWithinCalvingInterval_TriggersCTWS200));

        var calf1Birth = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-200));
        var calf2Birth = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10)); // 190 days apart (< 240 days)

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var calf1 = submission.AddAnimal("UK123456789001", dateBirth: calf1Birth, damGeneticEarTag: "UK999999888888");
        var calf2 = submission.AddAnimal("UK123456789002", dateBirth: calf2Birth, damGeneticEarTag: "UK999999888888");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(calf1.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws200);
        Assert.Contains(calf2.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws200);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_BlankBreed_TriggersCTWS014()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_BlankBreed_TriggersCTWS014));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal("UK123456789012", dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)), breed: " ");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws014);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_DamRecordedAsMale_TriggersCTWS195()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_DamRecordedAsMale_TriggersCTWS195));

        mockCattleService.Setup(c => c.GetCattleForHoldingAsync("12/345/6789", It.IsAny<CattleFilter?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new CattleResponse { EarTag = "UK999999888888", Sex = "Male" }]);

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            "UK123456789012",
            dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)),
            damSurrogateEarTag: "uk999999888888 ");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws195);
        Assert.DoesNotContain(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws202);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_SireHeldAsFemaleInAnotherSubmission_TriggersCTWS196()
    {
        var (dbContext, service) = CreateService(nameof(ValidateSubmissionAsync_SireHeldAsFemaleInAnotherSubmission_TriggersCTWS196));

        var earlier = new Submission("REF0", "12/345/6789", "USER1");
        earlier.AddAnimal("UK111111222222", Statuses.Complete, sex: "F");
        dbContext.Set<Submission>().Add(earlier);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal(
            "UK123456789012",
            dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)),
            sireEarTag: "UK111111222222");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws196);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_EarTagCompletedInAnotherSubmission_TriggersCTWS192()
    {
        var (dbContext, service) = CreateService(nameof(ValidateSubmissionAsync_EarTagCompletedInAnotherSubmission_TriggersCTWS192));

        var earlier = new Submission("REF0", "12/345/6789", "USER1");
        earlier.AddAnimal("UK123456789012", Statuses.Complete);
        var pendingOnly = new Submission("REF2", "12/345/6789", "USER1");
        pendingOnly.AddAnimal("UK123456789013", Statuses.Pending);
        dbContext.Set<Submission>().AddRange(earlier, pendingOnly);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var used = submission.AddAnimal("uk123456789012", dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)));
        var free = submission.AddAnimal("UK123456789013", dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)));

        await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.Contains(used.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws192);
        Assert.DoesNotContain(free.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws192);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_EarTagAllocatedToAnAnimalRecord_TriggersCTWS192()
    {
        var (dbContext, service) = CreateService(nameof(ValidateSubmissionAsync_EarTagAllocatedToAnAnimalRecord_TriggersCTWS192));

        var earlier = new Submission("REF0", "12/345/6789", "USER1");
        var allocated = earlier.AddAnimal("UK123456789012");
        dbContext.Set<Submission>().Add(earlier);
        dbContext.Set<Animal>().Add(new Animal(allocated, "UK123456789012"));
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var used = submission.AddAnimal("uk 123456 789012", dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)));
        var free = submission.AddAnimal("UK123456789013", dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)));

        await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.Contains(used.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws192);
        Assert.DoesNotContain(free.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws192);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_EarTagAllocatedByThisSubmission_IsNotAlreadyUsed()
    {
        var (dbContext, service) = CreateService(nameof(ValidateSubmissionAsync_EarTagAllocatedByThisSubmission_IsNotAlreadyUsed));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var animal = submission.AddAnimal("UK123456789012", dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)));
        dbContext.Set<Submission>().Add(submission);
        dbContext.Set<Animal>().Add(new Animal(animal, "UK123456789012"));
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.DoesNotContain(animal.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws192);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_DamCalvedWithinIntervalInAnotherSubmission_TriggersCTWS200()
    {
        var (dbContext, service) = CreateService(nameof(ValidateSubmissionAsync_DamCalvedWithinIntervalInAnotherSubmission_TriggersCTWS200));

        var earlier = new Submission("REF0", "12/345/6789", "USER1");
        earlier.AddAnimal("UK123456789001", Statuses.Complete, dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-100)), damSurrogateEarTag: "UK999999888888");
        dbContext.Set<Submission>().Add(earlier);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var calf = submission.AddAnimal("UK123456789002", dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10)), damGeneticEarTag: "UK999999888888");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(calf.Errors, e => e.ErrorCode == ValidationRuleCodes.Ctws200);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_SameDayTwins_DoNotTriggerCTWS200()
    {
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_SameDayTwins_DoNotTriggerCTWS200));

        var birth = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10));
        var submission = new Submission("REF1", "12/345/6789", "USER1");
        var twin1 = submission.AddAnimal("UK123456789001", dateBirth: birth, damGeneticEarTag: "UK999999888888");
        var twin2 = submission.AddAnimal("UK123456789002", dateBirth: birth, damGeneticEarTag: "UK999999888888");

        var result = await service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken);

        Assert.True(result.IsValid);
        Assert.Empty(twin1.Errors);
        Assert.Empty(twin2.Errors);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_WhenTheHoldingsAnimalsCannotBeRead_Fails()
    {
        // The holding's animals come from LIS's own database, so a failure there fails validation rather than
        // letting an ear tag already in use through.
        var (_, service) = CreateService(nameof(ValidateSubmissionAsync_WhenTheHoldingsAnimalsCannotBeRead_Fails));

        mockCattleService.Setup(c => c.GetCattleForHoldingAsync("12/345/6789", It.IsAny<CattleFilter?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database unavailable"));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        submission.AddAnimal("UK123456789012", dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ValidateSubmissionAsync(submission, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ValidateSubmissionByIdAsync_ValidatesAndPersistsChanges()
    {
        var (dbContext, service) = CreateService(nameof(ValidateSubmissionByIdAsync_ValidatesAndPersistsChanges));

        var submission = new Submission("REF1", "12/345/6789", "USER1");
        submission.AddAnimal("UK123456789012", dateBirth: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)));

        dbContext.Set<Submission>().Add(submission);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await service.ValidateSubmissionByIdAsync(submission.Id, TestContext.Current.CancellationToken);

        Assert.True(result.IsValid);
        Assert.Equal(Statuses.Complete, result.Status);

        var persisted = await dbContext.Set<Submission>()
            .Include(s => s.Animals)
            .FirstOrDefaultAsync(s => s.Id == submission.Id, TestContext.Current.CancellationToken);

        Assert.NotNull(persisted);
        Assert.Equal(Statuses.Complete, persisted.Status);
        Assert.Equal(Statuses.Complete, persisted.Animals.First().Status);
    }

    private (DbContext DbContext, SubmissionValidationService Service) CreateService(string dbName)
    {
        var dbOptions = new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;

        var dbContext = new TestDbContext(dbOptions);
        var optionsWrapper = Options.Create(options);
        var service = new SubmissionValidationService(dbContext, mockCattleService.Object, optionsWrapper, NullLogger<SubmissionValidationService>.Instance);

        return (dbContext, service);
    }

    private class TestDbContext(DbContextOptions<TestDbContext> options)
        : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Submission>(builder =>
            {
                builder.ToTable("submissions", "public");
                builder.HasKey(e => e.Id);
                builder.HasMany(e => e.Animals).WithOne(a => a.Submission).HasForeignKey(a => a.SubmissionId);
            });

            modelBuilder.Entity<SubmissionAnimal>(builder =>
            {
                builder.ToTable("submission_animals", "public");
                builder.HasKey(e => e.Id);
                builder.HasMany(e => e.Errors).WithOne(a => a.Animal).HasForeignKey(a => a.AnimalId);
            });

            modelBuilder.Entity<SubmissionAnimalError>(builder =>
            {
                builder.ToTable("submission_animal_errors", "public");
                builder.HasKey(e => e.Id);
            });

            modelBuilder.Entity<Animal>(builder =>
            {
                builder.ToTable("animals", "public");
                builder.HasKey(e => e.Id);
                builder.Property(e => e.Id).ValueGeneratedNever();
                builder.HasMany(e => e.Errors).WithOne().HasForeignKey(e => e.AnimalId);
            });

            modelBuilder.Entity<AnimalError>(builder =>
            {
                builder.ToTable("animal_errors", "public");
                builder.HasKey(e => e.Id);
                builder.Property(e => e.Id).ValueGeneratedNever();
            });
        }
    }
}
