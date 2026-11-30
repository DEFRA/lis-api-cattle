// <copyright file="EarTagServiceTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Lis.Api.Tests;

using Defra.Lis.Api.Services;
using Defra.Lis.Database.Configurations;
using Defra.Lis.Entities;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.EntityFrameworkCore;

public class EarTagServiceTests
{
    private const string Cph = "12/345/6789";

    private readonly TestDbContext context;
    private readonly EarTagService service;

    public EarTagServiceTests()
    {
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        context = new TestDbContext(options);
        service = new EarTagService(context);
    }

    [Fact]
    public async Task GetForHoldingAsync_WithoutAStatus_ReturnsEveryTagForTheHoldingOrderedByTag()
    {
        await SeedAsync(
            new EarTag("UK123456700003", Cph, EarTagStatus.Used),
            new EarTag("UK123456700001", Cph),
            new EarTag("UK123456700002", Cph, EarTagStatus.Cancelled),
            new EarTag("UK999999700001", "99/999/9999"));

        var result = await service.GetForHoldingAsync(Cph, null, TestContext.Current.CancellationToken);

        Assert.Equal(["UK123456700001", "UK123456700002", "UK123456700003"], result.Select(t => t.Tag));
        Assert.Equal(["NEW", "CANCELLED", "USED"], result.Select(t => t.Status));
    }

    [Theory]
    [InlineData("NEW")]
    [InlineData(" new ")]
    public async Task GetForHoldingAsync_New_ReturnsAvailableTagsOnly(string status)
    {
        await SeedAsync(
            new EarTag("UK123456700001", Cph),
            new EarTag("UK123456700002", Cph),
            new EarTag("UK123456700003", Cph, EarTagStatus.Dead),
            new EarTag("UK123456700004", Cph, EarTagStatus.Cancelled),
            new EarTag("UK123456700005", Cph, EarTagStatus.Used));

        var result = await service.GetForHoldingAsync(Cph, status, TestContext.Current.CancellationToken);

        Assert.Equal(["UK123456700001", "UK123456700002"], result.Select(t => t.Tag));
        Assert.All(result, t => Assert.Equal("NEW", t.Status));
    }

    [Fact]
    public async Task GetForHoldingAsync_WithAStatusCode_ReturnsTagsInThatStatus()
    {
        await SeedAsync(
            new EarTag("UK123456700001", Cph),
            new EarTag("UK123456700002", Cph, EarTagStatus.Used));

        var result = await service.GetForHoldingAsync(Cph, "used", TestContext.Current.CancellationToken);

        Assert.Equal("UK123456700002", Assert.Single(result).Tag);
    }

    [Theory]
    [InlineData("lost")]
    [InlineData("available")]
    [InlineData("3")]
    public async Task GetForHoldingAsync_WithAStatusOutsideTheAllowedValues_ThrowsArgumentException(string status)
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(
            () => service.GetForHoldingAsync(Cph, status, TestContext.Current.CancellationToken));

        Assert.Contains("NEW, CANCELLED, USED, DEAD", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetForHoldingAsync_ForAHoldingWithNoTags_ReturnsEmpty()
    {
        var result = await service.GetForHoldingAsync(Cph, null, TestContext.Current.CancellationToken);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetAsync_IgnoresSpacesAndCase()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph));

        var result = await service.GetAsync("uk 123456 700001", TestContext.Current.CancellationToken);

        Assert.Equal("UK123456700001", result.Tag);
        Assert.Equal(Cph, result.Cph);
    }

    [Fact]
    public async Task GetAsync_ForAnUnknownTag_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(
            () => service.GetAsync("UK000000000000", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MarkUsedAsync_SavesTheNewStatus()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph));

        var result = await service.MarkUsedAsync("UK123456700001", "keeper", TestContext.Current.CancellationToken);

        Assert.Equal("USED", result.Status);
        Assert.Equal("keeper", result.StatusChangedBy);
        Assert.Equal(EarTagStatus.Used, (await ReloadAsync("UK123456700001")).Status);
    }

    [Fact]
    public async Task CancelAsync_AUsedTag_ThrowsConflictAndSavesNothing()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph, EarTagStatus.Used));

        var ex = await Assert.ThrowsAsync<ConflictException>(
            () => service.CancelAsync("UK123456700001", "Lost", "keeper", TestContext.Current.CancellationToken));

        Assert.Contains("USED", ex.Message, StringComparison.Ordinal);
        Assert.Equal(EarTagStatus.Used, (await ReloadAsync("UK123456700001")).Status);
    }

    [Fact]
    public async Task CancelAsync_WithoutAReason_ThrowsArgumentException()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph));

        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => service.CancelAsync("UK123456700001", " ", "keeper", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CancelThenReinstate_MakesTheTagAvailableAgain()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph));

        var cancelled = await service.CancelAsync("UK123456700001", "Damaged", "keeper", TestContext.Current.CancellationToken);
        var reinstated = await service.ReinstateAsync("UK123456700001", "Found", "officer", TestContext.Current.CancellationToken);

        Assert.Equal("CANCELLED", cancelled.Status);
        Assert.Equal("Damaged", cancelled.StatusReason);
        Assert.Equal("NEW", reinstated.Status);
        Assert.True(reinstated.IsAvailable);
        Assert.Equal("officer", reinstated.StatusChangedBy);
    }

    [Fact]
    public async Task ReinstateAsync_ATagThatIsNotCancelled_ThrowsConflict()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph));

        await Assert.ThrowsAsync<ConflictException>(
            () => service.ReinstateAsync("UK123456700001", null, "officer", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DeathThenResurrection_SavesEachStatus()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph, EarTagStatus.Used));

        var dead = await service.RecordDeathAsync("UK123456700001", null, "keeper", TestContext.Current.CancellationToken);
        Assert.Equal("DEAD", dead.Status);
        Assert.Equal(EarTagStatus.Dead, (await ReloadAsync("UK123456700001")).Status);

        var alive = await service.ResurrectAsync("UK123456700001", "Found alive", "officer", TestContext.Current.CancellationToken);
        Assert.Equal("USED", alive.Status);
        Assert.Equal("Found alive", alive.StatusReason);
        Assert.Equal(EarTagStatus.Used, (await ReloadAsync("UK123456700001")).Status);
    }

    [Fact]
    public async Task RecordDeathAsync_ANewTag_ThrowsConflict()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph));

        await Assert.ThrowsAsync<ConflictException>(
            () => service.RecordDeathAsync("UK123456700001", null, "keeper", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ResurrectAsync_ACancelledTag_ThrowsConflict()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph, EarTagStatus.Cancelled));

        await Assert.ThrowsAsync<ConflictException>(
            () => service.ResurrectAsync("UK123456700001", null, "officer", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MarkUsedAsync_ForAnUnknownTag_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(
            () => service.MarkUsedAsync("UK000000000000", "keeper", TestContext.Current.CancellationToken));
    }

    private async Task SeedAsync(params EarTag[] earTags)
    {
        context.Set<EarTag>().AddRange(earTags);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        context.ChangeTracker.Clear();
    }

    private async Task<EarTag> ReloadAsync(string tag)
    {
        context.ChangeTracker.Clear();
        return await context.Set<EarTag>().SingleAsync(t => t.Tag == tag, TestContext.Current.CancellationToken);
    }

    private sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.ApplyConfiguration(new EarTagConfiguration());
    }
}
