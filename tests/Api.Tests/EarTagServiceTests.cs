// <copyright file="EarTagServiceTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using Defra.Livestock.Api.Data;
using Defra.Livestock.Api.Data.Entities;
using Defra.Livestock.Api.Data.Mappings;
using Defra.Livestock.Api.Services;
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
        service = new EarTagService(context, context);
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

    [Fact]
    public async Task GetAsync_ReadsFromTheReadOnlyContext()
    {
        var (splitService, write, read) = await CreateServiceWithSeparateContextsAsync(
            writeTag: new EarTag("UK123456700001", Cph, EarTagStatus.Used),
            readTag: new EarTag("UK123456700001", Cph));

        var result = await splitService.GetAsync("UK123456700001", TestContext.Current.CancellationToken);

        Assert.Equal("NEW", result.Status);
        await write.DisposeAsync();
        await read.DisposeAsync();
    }

    [Fact]
    public async Task GetForHoldingAsync_ReadsFromTheReadOnlyContext()
    {
        var (splitService, write, read) = await CreateServiceWithSeparateContextsAsync(
            writeTag: new EarTag("UK123456700001", Cph, EarTagStatus.Used),
            readTag: new EarTag("UK123456700001", Cph));

        var result = await splitService.GetForHoldingAsync(Cph, null, TestContext.Current.CancellationToken);

        Assert.Equal("NEW", Assert.Single(result).Status);
        await write.DisposeAsync();
        await read.DisposeAsync();
    }

    [Fact]
    public async Task MarkUsedAsync_ReadsAndWritesTheReadWriteContextOnly()
    {
        // The read-only copy says USED, which MarkUsed would reject: the change must load from the read-write context.
        var (splitService, write, read) = await CreateServiceWithSeparateContextsAsync(
            writeTag: new EarTag("UK123456700001", Cph),
            readTag: new EarTag("UK123456700001", Cph, EarTagStatus.Used));

        var result = await splitService.MarkUsedAsync("UK123456700001", "keeper", TestContext.Current.CancellationToken);

        Assert.Equal("USED", result.Status);
        write.ChangeTracker.Clear();
        var written = await write.Set<EarTag>().SingleAsync(t => t.Tag == "UK123456700001", TestContext.Current.CancellationToken);
        Assert.Equal(EarTagStatus.Used, written.Status);
        Assert.Equal("keeper", written.StatusChangedBy);
        var unread = await read.Set<EarTag>().AsNoTracking().SingleAsync(t => t.Tag == "UK123456700001", TestContext.Current.CancellationToken);
        Assert.Null(unread.StatusChangedBy);
        await write.DisposeAsync();
        await read.DisposeAsync();
    }

    /// <summary>
    /// A service on the production context types, each on its own in-memory database, so a test can tell which one
    /// the service used. The same tag is stored in each, in a different status.
    /// </summary>
    private static async Task<(EarTagService Service, CattleDbContext Write, CattleReadDbContext Read)> CreateServiceWithSeparateContextsAsync(
        EarTag writeTag,
        EarTag readTag)
    {
        var write = new CattleDbContext(
            new DbContextOptionsBuilder<CattleDbContext>().UseInMemoryDatabase("Write_" + Guid.NewGuid()).Options);
        var read = new CattleReadDbContext(
            new DbContextOptionsBuilder<CattleReadDbContext>().UseInMemoryDatabase("Read_" + Guid.NewGuid()).Options);

        write.Set<EarTag>().Add(writeTag);
        await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        write.ChangeTracker.Clear();

        read.Set<EarTag>().Add(readTag);
        await read.SaveChangesAsync(TestContext.Current.CancellationToken);
        read.ChangeTracker.Clear();

        return (new EarTagService(write, read), write, read);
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
            modelBuilder.ApplyConfiguration(new EarTagConfiguration()).ApplyConfiguration(new EarTagPieceConfiguration());
    }
}
