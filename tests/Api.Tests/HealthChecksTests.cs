// <copyright file="HealthChecksTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Defra.Livestock.Api.Models;

public class HealthChecksTests
{
    [Fact]
    public void ComponentHealthResult_ConstructorsAndProperties_InitializeCorrectly()
    {
        // Arrange
        var data = new Dictionary<string, object> { ["testKey"] = "testValue" };

        // Act
        var resultWithTimeSpan = new ComponentHealthResult("Healthy", "All good", TimeSpan.FromSeconds(1.5), data);
        var resultWithDouble = new ComponentHealthResult("Degraded", "Slow", 2.5, data);
        var defaultResult = new ComponentHealthResult("Unhealthy");

        // Assert
        resultWithTimeSpan.Status.ShouldBe("Healthy");
        resultWithTimeSpan.Description.ShouldBe("All good");
        resultWithTimeSpan.DurationSeconds.ShouldBe(1.5);
        resultWithTimeSpan.Data.ShouldBe(data);

        resultWithDouble.Status.ShouldBe("Degraded");
        resultWithDouble.Description.ShouldBe("Slow");
        resultWithDouble.DurationSeconds.ShouldBe(2.5);
        resultWithDouble.Data.ShouldBe(data);

        defaultResult.Status.ShouldBe("Unhealthy");
        defaultResult.Description.ShouldBeNull();
        defaultResult.DurationSeconds.ShouldBe(0);
        defaultResult.Data.ShouldBeNull();
    }

    [Fact]
    public void HealthCheckResponse_ConstructorsAndProperties_InitializeCorrectly()
    {
        // Arrange
        var entries = new Dictionary<string, ComponentHealthResult>
        {
            ["database"] = new("Healthy", "DB OK", 0.05),
            ["queue"] = new("Healthy", "Queue OK", 0.02),
        };

        // Act
        var responseWithTimeSpan = new HealthCheckResponse("Healthy", TimeSpan.FromSeconds(0.07), entries);
        var responseWithDouble = new HealthCheckResponse("Unhealthy", 1.25, entries);

        // Assert
        responseWithTimeSpan.Status.ShouldBe("Healthy");
        responseWithTimeSpan.TotalDurationSeconds.ShouldBe(0.07);
        responseWithTimeSpan.Entries.Count.ShouldBe(2);

        responseWithDouble.Status.ShouldBe("Unhealthy");
        responseWithDouble.TotalDurationSeconds.ShouldBe(1.25);
        responseWithDouble.Entries.ShouldBe(entries);
    }
}
