using Microsoft.EntityFrameworkCore;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Acquisition;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// Covers the season-pack completeness gate in the due sweep. Gaps surface as
/// <see cref="Prismedia.Application.Acquisition.DueMonitor.MissingChildFallback"/> dues (the handler then
/// requests each missing episode individually). Once complete, transient acquisition bookkeeping is
/// detached while the stable Entity monitor remains active until the user explicitly turns it off.
/// </summary>
public sealed class EfMonitorStoreSeasonFallbackTests {
    [Fact]
    public async Task PartialAlbumWithWantedTracksIsDueForTrackFallback() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var albumId = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = albumId, KindCode = EntityKind.AudioLibrary.ToCode(), Title = "Album",
            CreatedAt = now, UpdatedAt = now
        });
        db.Entities.Add(new EntityRow {
            Id = Guid.NewGuid(), KindCode = EntityKind.AudioTrack.ToCode(), Title = "Missing Track",
            ParentEntityId = albumId, IsWanted = true, SortOrder = 2, CreatedAt = now, UpdatedAt = now
        });
        var acquisitionId = Guid.NewGuid();
        db.Acquisitions.Add(new AcquisitionRow {
            Id = acquisitionId, Kind = EntityKind.AudioLibrary, Status = AcquisitionStatus.Imported,
            Title = "Artist Album", EntityId = albumId, ExternalIdsJson = "{}", SourceUrlsJson = "[]",
            CreatedAt = now, UpdatedAt = now
        });
        db.AcquisitionImportHints.Add(new AcquisitionImportHintRow {
            Id = Guid.NewGuid(), AcquisitionId = acquisitionId, EntityId = albumId,
            SourcePath = "/downloads/artist/album", Consumed = true, CreatedAt = now, UpdatedAt = now
        });
        await db.SaveChangesAsync();
        var store = new EfMonitorStore(db);
        await store.StartAsync(acquisitionId, EntityKind.AudioLibrary, "Artist Album", "Artist", CancellationToken.None);

        var fallback = Assert.Single(await store.ListDueMonitorsAsync(360, CancellationToken.None));

        Assert.True(fallback.MissingChildFallback);
        Assert.Equal(albumId, fallback.EntityId);
    }

    [Fact]
    public async Task ImportedSeasonWithWantedEpisodesIsDueForMissingChildFallback() {
        await using var db = CreateContext();
        var (store, seasonEntityId, _) = await SeedImportedSeasonAsync(db, wantedEpisodes: 2, hintConsumed: true);

        var due = await store.ListDueMonitorsAsync(360, CancellationToken.None);

        var fallback = Assert.Single(due);
        Assert.True(fallback.MissingChildFallback);
        Assert.Equal(seasonEntityId, fallback.EntityId);
        // The monitor must NOT fulfill while the season has holes — the handler fulfills after covering them.
        Assert.Equal(MonitorStatus.Active, (await store.ListAsync(CancellationToken.None))[0].Status);
    }

    [Fact]
    public async Task ImportedSeasonAwaitingScanReconcileIsNotDueAndStaysActive() {
        // An unconsumed import hint means the scan hasn't bound the pack's files yet — episode
        // completeness can't be judged, so the sweep neither fulfills nor emits fallback work.
        await using var db = CreateContext();
        var (store, _, _) = await SeedImportedSeasonAsync(db, wantedEpisodes: 2, hintConsumed: false);

        Assert.Empty(await store.ListDueMonitorsAsync(360, CancellationToken.None));
        Assert.Equal(MonitorStatus.Active, (await store.ListAsync(CancellationToken.None))[0].Status);
    }

    [Fact]
    public async Task ImportedSeasonWithNoWantedEpisodesDetachesAcquisitionButKeepsEntityIntentActive() {
        await using var db = CreateContext();
        var (store, _, _) = await SeedImportedSeasonAsync(db, wantedEpisodes: 0, hintConsumed: true);

        Assert.Empty(await store.ListDueMonitorsAsync(360, CancellationToken.None));
        var monitor = Assert.Single(await store.ListAsync(CancellationToken.None));
        Assert.Equal(MonitorStatus.Active, monitor.Status);
        Assert.Null(monitor.AcquisitionId);
    }

    [Fact]
    public async Task MissingChildFallbackHonorsTheSearchInterval() {
        await using var db = CreateContext();
        var (store, _, monitorId) = await SeedImportedSeasonAsync(db, wantedEpisodes: 1, hintConsumed: true);
        await store.MarkSearchedAsync(monitorId, CancellationToken.None);

        Assert.Empty(await store.ListDueMonitorsAsync(360, CancellationToken.None));
        Assert.Equal(MonitorStatus.Active, (await store.ListAsync(CancellationToken.None))[0].Status);
    }

    [Fact]
    public async Task FailedSeasonWithWantedEpisodesFallsBackToEpisodeSearches() {
        await using var db = CreateContext();
        var (store, seasonEntityId, _) = await SeedSeasonAsync(
            db, AcquisitionStatus.Failed, wantedEpisodes: 2);

        var due = await store.ListDueMonitorsAsync(360, CancellationToken.None);

        var fallback = Assert.Single(due);
        Assert.True(fallback.MissingChildFallback);
        Assert.Equal(seasonEntityId, fallback.EntityId);
    }

    [Fact]
    public async Task TerminalHandoffMakesSeasonFallbackDueImmediately() {
        await using var db = CreateContext();
        var (store, seasonEntityId, monitorId) = await SeedSeasonAsync(
            db, AcquisitionStatus.Failed, wantedEpisodes: 2);
        await store.MarkSearchedAsync(monitorId, CancellationToken.None);
        Assert.Empty(await store.ListDueMonitorsAsync(360, CancellationToken.None));
        var acquisitionId = await db.Monitors
            .Where(row => row.Id == monitorId)
            .Select(row => row.AcquisitionId!.Value)
            .SingleAsync();

        await store.MarkSearchDueByAcquisitionAsync(acquisitionId, CancellationToken.None);

        var fallback = Assert.Single(await store.ListDueMonitorsAsync(360, CancellationToken.None));
        Assert.True(fallback.MissingChildFallback);
        Assert.Equal(seasonEntityId, fallback.EntityId);
    }

    [Fact]
    public async Task SeasonSearchWithoutAnAcceptablePackFallsBackToEpisodeSearches() {
        await using var db = CreateContext();
        var (store, seasonEntityId, _) = await SeedSeasonAsync(
            db, AcquisitionStatus.AwaitingSelection, wantedEpisodes: 2);

        var due = await store.ListDueMonitorsAsync(360, CancellationToken.None);

        var fallback = Assert.Single(due);
        Assert.True(fallback.MissingChildFallback);
        Assert.Equal(seasonEntityId, fallback.EntityId);
    }

    [Fact]
    public async Task UnimportableSeasonWithWantedEpisodesFallsBackToEpisodeSearches() {
        await using var db = CreateContext();
        var (store, seasonEntityId, _) = await SeedSeasonAsync(
            db, AcquisitionStatus.ManualImportRequired, wantedEpisodes: 2);

        var due = await store.ListDueMonitorsAsync(360, CancellationToken.None);

        var fallback = Assert.Single(due);
        Assert.True(fallback.MissingChildFallback);
        Assert.Equal(seasonEntityId, fallback.EntityId);
    }

    [Theory]
    [InlineData(AcquisitionStatus.ManualImportRequired, false)]
    [InlineData(AcquisitionStatus.Failed, true)]
    [InlineData(AcquisitionStatus.Imported, true)]
    public async Task AlbumHeldForReviewDoesNotStartTrackSearches(AcquisitionStatus status, bool searchesTracks) {
        await using var db = CreateContext();
        var (store, _, _) = await SeedSeasonAsync(
            db, status, wantedEpisodes: 2, unitKind: EntityKind.AudioLibrary, childKind: EntityKind.AudioTrack);

        var due = await store.ListDueMonitorsAsync(360, CancellationToken.None);

        Assert.Equal(searchesTracks, due.Any(monitor => monitor.MissingChildFallback));
    }

    [Fact]
    public async Task SeasonWithAnAcceptablePackDoesNotStartEpisodeSearches() {
        await using var db = CreateContext();
        var (store, _, _) = await SeedSeasonAsync(
            db, AcquisitionStatus.AwaitingSelection, wantedEpisodes: 2, acceptedCandidates: 1);

        Assert.Empty(await store.ListDueMonitorsAsync(360, CancellationToken.None));
    }

    private static async Task<(EfMonitorStore Store, Guid SeasonEntityId, Guid MonitorId)> SeedImportedSeasonAsync(
        PrismediaDbContext db, int wantedEpisodes, bool hintConsumed) {
        return await SeedSeasonAsync(
            db,
            AcquisitionStatus.Imported,
            wantedEpisodes,
            hintConsumed);
    }

    private static async Task<(EfMonitorStore Store, Guid SeasonEntityId, Guid MonitorId)> SeedSeasonAsync(
        PrismediaDbContext db,
        AcquisitionStatus status,
        int wantedEpisodes,
        bool hintConsumed = true,
        int acceptedCandidates = 0,
        EntityKind unitKind = EntityKind.VideoSeason,
        EntityKind childKind = EntityKind.VideoEpisode) {
        var now = DateTimeOffset.UtcNow;
        var seasonEntityId = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = seasonEntityId, KindCode = unitKind.ToCode(), Title = "Season 1",
            CreatedAt = now, UpdatedAt = now
        });
        for (var episode = 1; episode <= wantedEpisodes; episode++) {
            db.Entities.Add(new EntityRow {
                Id = Guid.NewGuid(), KindCode = childKind.ToCode(), Title = $"Episode {episode}",
                ParentEntityId = seasonEntityId, IsWanted = true, SortOrder = episode,
                CreatedAt = now, UpdatedAt = now
            });
        }

        var acquisitionId = Guid.NewGuid();
        db.Acquisitions.Add(new AcquisitionRow {
            Id = acquisitionId, Kind = unitKind, Status = status, Title = "Show S01",
            EntityId = seasonEntityId, ExternalIdsJson = "{}", SourceUrlsJson = "[]", CreatedAt = now, UpdatedAt = now
        });
        if (status == AcquisitionStatus.Imported) {
            db.AcquisitionImportHints.Add(new AcquisitionImportHintRow {
                Id = Guid.NewGuid(), AcquisitionId = acquisitionId, EntityId = seasonEntityId,
                SourcePath = "/downloads/show-s01", Consumed = hintConsumed, CreatedAt = now, UpdatedAt = now
            });
        }
        for (var candidate = 0; candidate < acceptedCandidates; candidate++) {
            db.ReleaseCandidates.Add(new ReleaseCandidateRow {
                Id = Guid.NewGuid(),
                AcquisitionId = acquisitionId,
                IndexerName = "Indexer",
                Title = $"Show S01 pack {candidate}",
                Protocol = DownloadProtocol.Usenet,
                Score = 100 - candidate,
                Accepted = true,
                RejectionsJson = "[]",
                CreatedAt = now
            });
        }
        await db.SaveChangesAsync();

        var store = new EfMonitorStore(db);
        var view = await store.StartAsync(acquisitionId, unitKind, "Show S01", null, CancellationToken.None);
        return (store, seasonEntityId, view.Id);
    }

    private static PrismediaDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PrismediaDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}
