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

        result.Select(t => t.Tag).ShouldBe(["UK123456700001", "UK123456700002", "UK123456700003"]);
        result.Select(t => t.Status).ShouldBe(["NEW", "CANCELLED", "USED"]);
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

        result.Select(t => t.Tag).ShouldBe(["UK123456700001", "UK123456700002"]);
        result.ShouldAllBe(t => t.Status == "NEW");
    }

    [Fact]
    public async Task GetForHoldingAsync_WithAStatusCode_ReturnsTagsInThatStatus()
    {
        await SeedAsync(
            new EarTag("UK123456700001", Cph),
            new EarTag("UK123456700002", Cph, EarTagStatus.Used));

        var result = await service.GetForHoldingAsync(Cph, "used", TestContext.Current.CancellationToken);

        result.ShouldHaveSingleItem().Tag.ShouldBe("UK123456700002");
    }

    [Theory]
    [InlineData("lost")]
    [InlineData("available")]
    [InlineData("3")]
    public async Task GetForHoldingAsync_WithAStatusOutsideTheAllowedValues_ThrowsArgumentException(string status)
    {
        var ex = await Should.ThrowAsync<ArgumentException>(
            () => service.GetForHoldingAsync(Cph, status, TestContext.Current.CancellationToken));

        ex.Message.ShouldContain("NEW, CANCELLED, USED, DEAD", Case.Sensitive);
    }

    [Fact]
    public async Task GetForHoldingAsync_ForAHoldingWithNoTags_ReturnsEmpty()
    {
        var result = await service.GetForHoldingAsync(Cph, null, TestContext.Current.CancellationToken);

        result.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetAsync_IgnoresSpacesAndCase()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph));

        var result = await service.GetAsync("uk 123456 700001", TestContext.Current.CancellationToken);

        result.Tag.ShouldBe("UK123456700001");
        result.Cph.ShouldBe(Cph);
    }

    [Fact]
    public async Task GetAsync_ForAnUnknownTag_ThrowsNotFound()
    {
        await Should.ThrowAsync<NotFoundException>(
            () => service.GetAsync("UK000000000000", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MarkUsedAsync_SavesTheNewStatus()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph));

        var result = await service.MarkUsedAsync("UK123456700001", "keeper", TestContext.Current.CancellationToken);

        result.Status.ShouldBe("USED");
        result.StatusChangedBy.ShouldBe("keeper");
        (await ReloadAsync("UK123456700001")).Status.ShouldBe(EarTagStatus.Used);
    }

    [Fact]
    public async Task CancelAsync_AUsedTag_ThrowsConflictAndSavesNothing()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph, EarTagStatus.Used));

        var ex = await Should.ThrowAsync<ConflictException>(
            () => service.CancelAsync("UK123456700001", "Lost", "keeper", TestContext.Current.CancellationToken));

        ex.Message.ShouldContain("USED", Case.Sensitive);
        (await ReloadAsync("UK123456700001")).Status.ShouldBe(EarTagStatus.Used);
    }

    [Fact]
    public async Task CancelAsync_WithoutAReason_ThrowsArgumentException()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph));

        await Should.ThrowAsync<ArgumentException>(
            () => service.CancelAsync("UK123456700001", " ", "keeper", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CancelThenReinstate_MakesTheTagAvailableAgain()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph));

        var cancelled = await service.CancelAsync("UK123456700001", "Damaged", "keeper", TestContext.Current.CancellationToken);
        var reinstated = await service.ReinstateAsync("UK123456700001", "Found", "officer", TestContext.Current.CancellationToken);

        cancelled.Status.ShouldBe("CANCELLED");
        cancelled.StatusReason.ShouldBe("Damaged");
        reinstated.Status.ShouldBe("NEW");
        reinstated.IsAvailable.ShouldBeTrue();
        reinstated.StatusChangedBy.ShouldBe("officer");
    }

    [Fact]
    public async Task ReinstateAsync_ATagThatIsNotCancelled_ThrowsConflict()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph));

        await Should.ThrowAsync<ConflictException>(
            () => service.ReinstateAsync("UK123456700001", null, "officer", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DeathThenResurrection_SavesEachStatus()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph, EarTagStatus.Used));

        var dead = await service.RecordDeathAsync("UK123456700001", null, "keeper", TestContext.Current.CancellationToken);
        dead.Status.ShouldBe("DEAD");
        (await ReloadAsync("UK123456700001")).Status.ShouldBe(EarTagStatus.Dead);

        var alive = await service.ResurrectAsync("UK123456700001", "Found alive", "officer", TestContext.Current.CancellationToken);
        alive.Status.ShouldBe("USED");
        alive.StatusReason.ShouldBe("Found alive");
        (await ReloadAsync("UK123456700001")).Status.ShouldBe(EarTagStatus.Used);
    }

    [Fact]
    public async Task RecordDeathAsync_ANewTag_ThrowsConflict()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph));

        await Should.ThrowAsync<ConflictException>(
            () => service.RecordDeathAsync("UK123456700001", null, "keeper", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ResurrectAsync_ACancelledTag_ThrowsConflict()
    {
        await SeedAsync(new EarTag("UK123456700001", Cph, EarTagStatus.Cancelled));

        await Should.ThrowAsync<ConflictException>(
            () => service.ResurrectAsync("UK123456700001", null, "officer", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MarkUsedAsync_ForAnUnknownTag_ThrowsNotFound()
    {
        await Should.ThrowAsync<NotFoundException>(
            () => service.MarkUsedAsync("UK000000000000", "keeper", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetAsync_ReadsFromTheReadOnlyContext()
    {
        var (splitService, write, read) = await CreateServiceWithSeparateContextsAsync(
            writeTag: new EarTag("UK123456700001", Cph, EarTagStatus.Used),
            readTag: new EarTag("UK123456700001", Cph));

        var result = await splitService.GetAsync("UK123456700001", TestContext.Current.CancellationToken);

        result.Status.ShouldBe("NEW");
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

        result.ShouldHaveSingleItem().Status.ShouldBe("NEW");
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

        result.Status.ShouldBe("USED");
        write.ChangeTracker.Clear();
        var written = await write.Set<EarTag>().SingleAsync(t => t.Tag == "UK123456700001", TestContext.Current.CancellationToken);
        written.Status.ShouldBe(EarTagStatus.Used);
        written.StatusChangedBy.ShouldBe("keeper");
        var unread = await read.Set<EarTag>().AsNoTracking().SingleAsync(t => t.Tag == "UK123456700001", TestContext.Current.CancellationToken);
        unread.StatusChangedBy.ShouldBeNull();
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
