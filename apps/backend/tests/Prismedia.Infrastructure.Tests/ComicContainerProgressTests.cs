using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Entities.Mappers;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Exercises detail cursors against real page reports and chapter-only reading history.</summary>
public sealed class ComicContainerProgressTests : IAsyncLifetime {
    private readonly PrismediaDbContext db = new(new DbContextOptionsBuilder<PrismediaDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly EfEntityReadService reads;
    private readonly EntityCapabilityService writes;
    private readonly Guid series;
    private readonly Guid volumeOne;
    private readonly Guid volumeTwo;
    private readonly Guid direct;
    private readonly Guid first;
    private readonly Guid second;
    private readonly Guid last;

    public ComicContainerProgressTests() {
        var user = TestUserContext.Admin();
        var repository = new EfEntityRepository(db, user, EntityMappers.Kinds(db), EntityMappers.Capabilities(db, user));
        var topology = new EfEntityProgressTopologyResolver(db, user);
        reads = new EfEntityReadService(db, user, repository, [], topology);
        writes = new EntityCapabilityService(repository, reads, topology);

        series = Add(EntityKind.ComicSeries);
        volumeTwo = Add(EntityKind.ComicVolume, series, 2);
        volumeOne = Add(EntityKind.ComicVolume, series, 1);
        direct = Add(EntityKind.ComicInstallment, series);
        second = Add(EntityKind.ComicInstallment, volumeOne, 2);
        first = Add(EntityKind.ComicInstallment, volumeOne, 1);
        last = Add(EntityKind.ComicInstallment, volumeTwo, 1);
    }

    public Task InitializeAsync() => db.SaveChangesAsync();
    public Task DisposeAsync() => db.DisposeAsync().AsTask();

    [Fact]
    public async Task ExistingPagePositionResumesAtBothAncestorsWithoutTouchingOtherVolumes() {
        var now = DateTimeOffset.UtcNow;
        History(second, now);
        History(last, now.AddMinutes(1), Guid.NewGuid());
        History(Add(EntityKind.ComicInstallment, volumeOne, 3, hidden: true), now.AddMinutes(2));
        History(Add(EntityKind.ComicInstallment, volumeOne, 4, source: false), now.AddMinutes(3));
        History(Add(EntityKind.ComicInstallment, Add(EntityKind.ComicVolume, series, 3, hidden: true)), now.AddMinutes(4));
        await db.SaveChangesAsync();

        var root = await Progress(series);
        Assert.Equal((second, ProgressUnit.Item, 2, 4), (root.CurrentEntityId, root.Unit, root.Index, root.Total));
        Assert.Equal(0.125, root.ConsumedPercent);
        var volume = await Progress(volumeOne);
        Assert.Equal((second, 1, 2), (volume.CurrentEntityId, volume.Index, volume.Total));
        Assert.Null((await Progress(volumeTwo)).CurrentEntityId);
        Assert.Equal(4, (await Progress(second)).Index);
        Assert.False(await db.UserEntityStates.AnyAsync(row => row.EntityId == series || row.EntityId == volumeOne));
    }

    [Fact]
    public async Task ChapterWithOnlyACursorUsesTheSameCoverageOnEachDetail() {
        History(second, DateTimeOffset.UtcNow);
        db.UserEntityStates.Local.Single().ProgressConsumedCount = 0;
        await db.SaveChangesAsync();

        var chapter = await Progress(second);
        Assert.Equal(0.5, chapter.ConsumedPercent);
        Assert.Equal(chapter.ConsumedPercent / 2, (await Progress(volumeOne)).ConsumedPercent);
        Assert.Equal(chapter.ConsumedPercent / 4, (await Progress(series)).ConsumedPercent);
    }

    [Fact]
    public async Task FinishingChaptersAdvancesAcrossVolumesSkipsReadChaptersAndReturnsToGaps() {
        Assert.Null((await Progress(series)).CurrentEntityId);
        await Read(direct, completed: true);
        Assert.Equal(first, (await Progress(series)).CurrentEntityId);
        await Read(second, completed: true);
        Assert.Equal(last, (await Progress(series)).CurrentEntityId);
        Assert.Equal(first, (await Progress(volumeOne)).CurrentEntityId);
        await Read(last, completed: true);
        Assert.NotNull((await Progress(volumeTwo)).CompletedAt);
        Assert.Equal(first, (await Progress(series)).CurrentEntityId);
        await Read(first);
        Assert.Null((await Progress(series)).CompletedAt);
        await Read(first, completed: true);
        Assert.NotNull((await Progress(series)).CompletedAt);
        Assert.NotNull((await Progress(volumeOne)).CompletedAt);
        await Read(first, reset: true);
        Assert.Null((await Progress(series)).CompletedAt);
        Assert.Equal(first, (await Progress(volumeOne)).CurrentEntityId);
    }

    [Fact]
    public async Task ManualCompletionWinsUntilAChapterIsReopened() {
        await Read(second);
        await writes.ReportProgressAsync(series,
            new EntityProgressReport(last, ProgressUnit.Item, 3, 4, Completed: true), CancellationToken.None);
        Assert.NotNull((await Progress(series)).CompletedAt);
        await Read(first, reset: true);
        var root = await Progress(series);
        Assert.Null(root.CompletedAt);
        Assert.Equal(first, root.CurrentEntityId);
    }

    private Task Read(Guid id, bool? completed = null, bool reset = false) =>
        writes.ReportProgressAsync(id,
            new EntityProgressReport(id, ProgressUnit.Page, completed is true ? 9 : 0, 10, Completed: completed, Reset: reset),
            CancellationToken.None);

    private async Task<ProgressCapability> Progress(Guid id) {
        var card = await reads.GetAsync(id, hideNsfw: true, CancellationToken.None);
        return Assert.Single(card!.Capabilities.OfType<ProgressCapability>());
    }

    private void History(Guid chapter, DateTimeOffset at, Guid? user = null) =>
        db.UserEntityStates.Add(new UserEntityStateRow {
            UserId = user ?? TestUserContext.UserId, EntityId = chapter, ProgressCurrentEntityId = chapter,
            ProgressIndex = 4, ProgressTotal = 10, ProgressConsumedCount = 5, ProgressUnit = ProgressUnit.Page.ToCode(),
            ProgressUpdatedAt = at, UpdatedAt = at
        });

    private Guid Add(EntityKind kind, Guid? parent = null, int order = 0, bool hidden = false, bool source = true) {
        var id = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = id, KindCode = kind.ToCode(), ParentEntityId = parent, Title = kind.ToString(),
            SortOrder = order, IsNsfw = hidden
        });
        if (kind == EntityKind.ComicInstallment) {
            db.ComicInstallmentDetails.Add(new ComicInstallmentDetailRow {
                EntityId = id, InstallmentKind = ComicInstallmentKind.Chapter
            });
            db.EntityPageManifests.Add(new EntityPageManifestRow {
                EntityId = id, Direction = PageReadingDirection.LeftToRight, DefaultMode = ReaderMode.Paged
            });
            if (source) {
                db.EntityFiles.Add(new EntityFileRow {
                    Id = Guid.NewGuid(), EntityId = id, Role = EntityFileRole.Source, Path = $"/media/{id}.cbz"
                });
            }
        }
        return id;
    }
}
