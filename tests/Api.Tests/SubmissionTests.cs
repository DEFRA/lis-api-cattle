// <copyright file="SubmissionTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Defra.Livestock.Api.Data.Entities;

public class SubmissionTests
{
    [Fact]
    public void Constructor_RejectsAnEmptyId() =>
        Assert.Throws<ArgumentException>(() => new Submission(Guid.Empty, "REF", "10/081/1234", "user"));

    [Theory]
    [InlineData(null, null)]
    [InlineData(" ", null)]
    [InlineData("corr-1", "corr-1")]
    public void RecordCorrelationId_StoresOnlyARealValue(string? value, string? expected)
    {
        var submission = new Submission(Guid.NewGuid(), "REF", "10/081/1234", "user");

        submission.RecordCorrelationId(value);

        Assert.Equal(expected, submission.CorrelationId);
    }
}
