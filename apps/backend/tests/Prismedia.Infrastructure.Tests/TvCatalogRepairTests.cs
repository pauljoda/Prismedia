using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

public sealed class TvCatalogRepairTests {
    [Fact]
    public async Task AppliesWithTheProductionPostgresLifecycleAndQueueLocks() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var (series, season, duplicate) = Seed(db);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var repair = new TvCatalogRepair(db, new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)));
        var request = new TvCatalogRepair.Request(series.Id, season.Id, duplicate.Id);

        var preview = await repair.RunAsync(request, null, default);
        Assert.NotNull(preview.Confirmation);
        var applied = await repair.RunAsync(request, preview.Confirmation, default);

        Assert.Null(applied.Blocker);
        var archived = await db.Entities.AsNoTracking().SingleAsync(row => row.Id == duplicate.Id);
        Assert.True(archived.IsLibraryArchived);
        Assert.Null(archived.ParentEntityId);
        Assert.Single(await db.EntityFiles.ToArrayAsync());
    }

    [Fact]
    public async Task ArchivesDuplicateRecordsAndKeepsGenuineGapsAndAcquisitionHistory() {
        await using var db = CreateContext();
        var (series, season, duplicate) = Seed(db);
        var duplicateEpisode = db.Entities.Local.Single(row => row.ParentEntityId == duplicate.Id);
        var gap = Add(db, EntityKind.VideoEpisode, "Skipped episode", duplicate.Id, 2, wanted: true);
        var acquisitionId = Guid.NewGuid();
        db.Acquisitions.Add(new() {
            Id = acquisitionId, EntityId = duplicate.Id, Kind = EntityKind.VideoSeason, Status = AcquisitionStatus.Cancelled
        });
        db.AcquisitionHistory.Add(new() {
            Id = Guid.NewGuid(), AcquisitionId = acquisitionId, EntityId = duplicate.Id, Kind = EntityKind.VideoSeason
        });
        db.DownloadTransfers.Add(new() {
            Id = Guid.NewGuid(), AcquisitionId = acquisitionId, ClientItemId = "shared-transfer"
        });
        db.Monitors.Add(new() {
            Id = Guid.NewGuid(), AcquisitionId = acquisitionId, EntityId = duplicate.Id, Status = MonitorStatus.Paused
        });
        await db.SaveChangesAsync();
        var repair = new TvCatalogRepair(db, new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)));
        var request = new TvCatalogRepair.Request(series.Id, season.Id, duplicate.Id);

        var preview = await repair.RunAsync(request, null, default);
        Assert.NotNull(preview.Confirmation);
        Assert.Equal(series.Id, duplicate.ParentEntityId);
        var applied = await repair.RunAsync(request, preview.Confirmation, default);

        Assert.Null(applied.Blocker);
        Assert.True(duplicate.IsLibraryArchived);
        Assert.Null(duplicate.ParentEntityId);
        Assert.False(season.IsWanted);
        Assert.True(duplicateEpisode.IsLibraryArchived);
        Assert.Equal(duplicate.Id, duplicateEpisode.ParentEntityId);
        Assert.Equal(season.Id, gap.ParentEntityId);
        Assert.True(gap.IsWanted);
        Assert.False(gap.IsLibraryArchived);
        Assert.Single(db.EntityFiles);
        Assert.Equal(acquisitionId, Assert.Single(db.AcquisitionHistory).AcquisitionId);
        Assert.Equal(AcquisitionStatus.Cancelled, Assert.Single(db.Acquisitions).Status);
        Assert.Equal("shared-transfer", Assert.Single(db.DownloadTransfers).ClientItemId);
        Assert.Equal(MonitorStatus.Paused, Assert.Single(db.Monitors).Status);
    }

    [Fact]
    public async Task MovesPausedReviewToSurvivingSeasonWithoutChangingItsHistory() {
        await using var db = CreateContext();
        var (series, season, duplicate) = Seed(db);
        var acquisition = db.Acquisitions.Add(new() {
            Id = Guid.NewGuid(), EntityId = duplicate.Id, Status = AcquisitionStatus.ManualImportRequired
        }).Entity;
        var monitor = db.Monitors.Add(new() {
            Id = Guid.NewGuid(), EntityId = duplicate.Id, AcquisitionId = acquisition.Id, Status = MonitorStatus.Paused
        }).Entity;
        db.AcquisitionHistory.Add(new() { Id = Guid.NewGuid(), EntityId = duplicate.Id, AcquisitionId = acquisition.Id });
        await db.SaveChangesAsync();
        var repair = new TvCatalogRepair(db, new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)));
        var request = new TvCatalogRepair.Request(series.Id, season.Id, duplicate.Id);

        Assert.NotNull((await repair.RunAsync(request, null, default)).Blocker);
        request = request with { KeepReviewWithSeason = true };
        var preview = await repair.RunAsync(request, null, default);
        Assert.NotNull(preview.Confirmation);
        Assert.Null((await repair.RunAsync(request, preview.Confirmation, default)).Blocker);

        Assert.Equal(season.Id, acquisition.EntityId);
        Assert.Equal(season.Id, monitor.EntityId);
        Assert.Equal(AcquisitionStatus.ManualImportRequired, acquisition.Status);
        Assert.Equal(MonitorStatus.Paused, monitor.Status);
        Assert.Equal(duplicate.Id, Assert.Single(db.AcquisitionHistory).EntityId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosesOnlyAfterVerifyingTheAttachedBytesAndPreservesTheTransfer(bool fulfilledByScan) {
        await using var db = CreateContext();
        var (series, season, _) = Seed(db);
        var episode = db.Entities.Local.Single(row => row.ParentEntityId == season.Id);
        var file = Assert.Single(db.EntityFiles.Local);
        var path = Path.GetTempFileName();
        try {
            var bytes = new byte[] { 12, 34, 56 };
            await File.WriteAllBytesAsync(path, bytes);
            file.Path = path;
            file.SizeBytes = bytes.Length;
            db.MediaSources.Add(new() { Id = Guid.NewGuid(), EntityId = episode.Id, EntityFileId = file.Id, Path = path });
            var folder = Path.GetDirectoryName(path)!;
            var root = db.LibraryRoots.Add(new() { Id = Guid.NewGuid(), Path = Path.GetDirectoryName(folder)! }).Entity;
            db.EntitySources.Add(new() { EntityId = season.Id, Code = EntitySourceCode.Folder.ToCode(), Value = folder });
            var acquisition = db.Acquisitions.Add(new() {
                Id = Guid.NewGuid(), EntityId = season.Id, Kind = EntityKind.VideoSeason,
                Status = fulfilledByScan ? AcquisitionStatus.Cancelled : AcquisitionStatus.ManualImportRequired,
                StatusMessage = fulfilledByScan ? "Target Entity was fulfilled by another import or scan." : null,
                ImportManualReview = true, TargetLibraryRootId = root.Id
            }).Entity;
            var initialStatus = acquisition.Status;
            var transfer = db.DownloadTransfers.Add(new() {
                Id = Guid.NewGuid(), AcquisitionId = acquisition.Id, ContentPath = path, Progress = 1, ClientItemId = "retained"
            }).Entity;
            await db.SaveChangesAsync();
            var repair = new TvCatalogRepair(db, new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)));
            var request = new TvCatalogRepair.ReviewRequest(series.Id, acquisition.Id,
                [new(episode.Id, Convert.ToHexString(SHA256.HashData(bytes)))], []);
            var preview = await repair.ResolveReviewAsync(request, null, default);
            Assert.NotNull(preview.Confirmation);

            await File.WriteAllBytesAsync(path, [56, 34, 12]);
            Assert.NotNull((await repair.ResolveReviewAsync(request, preview.Confirmation, default)).Blocker);
            Assert.Equal(initialStatus, acquisition.Status);
            await File.WriteAllBytesAsync(path, bytes);
            preview = await repair.ResolveReviewAsync(request, null, default);
            Assert.Null((await repair.ResolveReviewAsync(request, preview.Confirmation, default)).Blocker);

            Assert.Equal(AcquisitionStatus.Imported, acquisition.Status);
            Assert.False(season.IsWanted);
            Assert.Equal(transfer.Id, Assert.Single(db.DownloadTransfers).Id);
            Assert.Equal(AcquisitionHistoryEvent.MappingRepaired, Assert.Single(db.AcquisitionHistory).Event);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        } finally {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task PublishesAnExactEpisodeLinkAndKeepsTheOriginalAndHeldDownload() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var directory = Directory.CreateTempSubdirectory();
        try {
            var libraryFolder = Directory.CreateDirectory(Path.Combine(directory.FullName, "library"));
            var seasonFolder = Directory.CreateDirectory(Path.Combine(libraryFolder.FullName, "Season 01"));
            var root = db.LibraryRoots.Add(new() { Id = Guid.NewGuid(), Path = libraryFolder.FullName, Label = "Test library" }).Entity;
            var series = Add(db, EntityKind.VideoSeries, "Series", null, null);
            var season = Add(db, EntityKind.VideoSeason, "First season", series.Id, 1, wanted: true);
            var episode = Add(db, EntityKind.VideoEpisode, "First episode", season.Id, 1, wanted: true);
            var archived = Add(db, EntityKind.VideoEpisode, episode.Title, null, 1);
            archived.IsLibraryArchived = true;
            db.EntitySources.Add(new() { EntityId = season.Id, Code = EntitySourceCode.Folder.ToCode(), Value = seasonFolder.FullName });
            var hold = db.Acquisitions.Add(new() {
                Id = Guid.NewGuid(), EntityId = season.Id, Kind = EntityKind.VideoSeason, TargetLibraryRootId = root.Id,
                Status = AcquisitionStatus.ManualImportRequired
            }).Entity;
            var bytes = new byte[] { 12, 34, 56 };
            var path = Path.Combine(directory.FullName, "staged.mkv");
            await File.WriteAllBytesAsync(path, bytes);
            var previousPath = Path.Combine(seasonFolder.FullName, "Incorrect media.mkv");
            await File.WriteAllBytesAsync(previousPath, [9, 8, 7]);
            var previous = db.EntityFiles.Add(new() {
                Id = Guid.NewGuid(), EntityId = episode.Id, Path = previousPath, Role = EntityFileRole.Source, SizeBytes = 3
            }).Entity;
            db.MediaSources.Add(new() {
                Id = Guid.NewGuid(), EntityId = episode.Id, EntityFileId = previous.Id, Path = previousPath
            });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var repair = new TvCatalogRepair(db, new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)));
            var request = new TvCatalogRepair.PlacementRequest(series.Id, season.Id, hold.Id, [
                new(episode.Id, 1, episode.Title, path, Convert.ToHexString(SHA256.HashData(bytes)),
                    "Series - S01E01 - First episode.mkv", null, archived.Id)
            ], []);
            var preview = await repair.PlaceReviewedSeasonAsync(request, null, default);
            Assert.NotNull(preview.Confirmation);

            Assert.Null((await repair.PlaceReviewedSeasonAsync(request, preview.Confirmation, default)).Blocker);

            var file = await db.EntityFiles.AsNoTracking().SingleAsync(row => row.Role == EntityFileRole.Source);
            var retained = await db.EntityFiles.AsNoTracking().SingleAsync(row => row.Id == previous.Id);
            Assert.Equal(episode.Id, file.EntityId);
            Assert.Equal(archived.Id, retained.EntityId);
            Assert.Equal(EntityFileRole.UnavailableSource, retained.Role);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(file.Path));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
            Assert.Equal(new byte[] { 9, 8, 7 }, await File.ReadAllBytesAsync(retained.Path));
            Assert.Equal(AcquisitionStatus.ManualImportRequired, (await db.Acquisitions.AsNoTracking().SingleAsync()).Status);
        } finally {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ReassignsTheExistingFileAndMediaRowsOnlyWhenTheReviewedBytesMatch() {
        await using var db = CreateContext();
        var (series, season, duplicate) = Seed(db);
        var oldOwner = Add(db, EntityKind.VideoEpisode, "The first episode", season.Id, 1);
        var target = Add(db, EntityKind.VideoEpisode, "The second episode", duplicate.Id, 2, wanted: true);
        var path = Path.GetTempFileName();
        try {
            var bytes = new byte[] { 12, 34, 56 };
            await File.WriteAllBytesAsync(path, bytes);
            var file = db.EntityFiles.Add(new() {
                Id = Guid.NewGuid(), EntityId = oldOwner.Id, Path = path, SizeBytes = bytes.Length, Role = EntityFileRole.Source
            }).Entity;
            var media = db.MediaSources.Add(new() {
                Id = Guid.NewGuid(), EntityId = oldOwner.Id, EntityFileId = file.Id, Path = path
            }).Entity;
            await db.SaveChangesAsync();
            var repair = new TvCatalogRepair(db, new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)));
            var move = new TvCatalogRepair.SourceMove(file.Id, oldOwner.Id, target.Id, Convert.ToHexString(SHA256.HashData(bytes)));
            var request = new TvCatalogRepair.Request(series.Id, season.Id, duplicate.Id, move);
            var preview = await repair.RunAsync(request, null, default);
            Assert.NotNull(preview.Confirmation);

            await File.WriteAllBytesAsync(path, [56, 34, 12]);
            Assert.NotNull((await repair.RunAsync(request, preview.Confirmation, default)).Blocker);
            Assert.Equal(oldOwner.Id, file.EntityId);

            await File.WriteAllBytesAsync(path, bytes);
            Assert.Null((await repair.RunAsync(request, preview.Confirmation, default)).Blocker);
            Assert.Equal(target.Id, file.EntityId);
            Assert.Equal(target.Id, media.EntityId);
            Assert.Equal(season.Id, target.ParentEntityId);
            Assert.False(target.IsWanted);
            Assert.True(oldOwner.IsLibraryArchived);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        } finally {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ConsolidatesAnEquivalentProbeAfterRenameAndRetainsTheOriginalTechnicalIds() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var (series, season, _) = Seed(db);
        var episode = Add(db, EntityKind.VideoEpisode, "Correct episode", season.Id, 2);
        var path = Path.GetTempFileName();
        try {
            var bytes = new byte[] { 12, 34, 56 };
            await File.WriteAllBytesAsync(path, bytes);
            var file = db.EntityFiles.Add(new() {
                Id = Guid.NewGuid(), EntityId = episode.Id, Path = path, SizeBytes = bytes.Length, Role = EntityFileRole.Source
            }).Entity;
            var old = db.MediaSources.Add(new() {
                Id = Guid.NewGuid(), EntityId = episode.Id, EntityFileId = file.Id, Path = path + ".previous",
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-1)
            }).Entity;
            var fresh = db.MediaSources.Add(new() {
                Id = Guid.NewGuid(), EntityId = episode.Id, EntityFileId = file.Id, Path = path,
                CreatedAt = DateTimeOffset.UtcNow
            }).Entity;
            var retainedStreamId = Guid.NewGuid();
            foreach (var source in new[] { old, fresh }) {
                db.MediaStreams.Add(new() {
                    Id = source == old ? retainedStreamId : Guid.NewGuid(),
                    EntityId = episode.Id, MediaSourceId = source.Id, Type = "video"
                });
            }
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var repair = new TvCatalogRepair(db, new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)));
            var input = new TvCatalogRepair.ProbeRequest(series.Id, file.Id, Convert.ToHexString(SHA256.HashData(bytes)));
            var preview = await repair.ReconcileProbeAsync(input, null, default);
            Assert.NotNull(preview.Confirmation);

            var applied = await repair.ReconcileProbeAsync(input, preview.Confirmation, default);

            Assert.Null(applied.Blocker);
            var retained = await db.MediaSources.AsNoTracking().SingleAsync();
            Assert.Equal(old.Id, retained.Id);
            Assert.Equal(path, retained.Path);
            Assert.Equal(retainedStreamId, (await db.MediaStreams.AsNoTracking().SingleAsync()).Id);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        } finally {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplyRefusesAChangedPreviewOrConflictingEpisodeIdentity(bool conflict) {
        await using var db = CreateContext();
        var (series, season, duplicate) = Seed(db);
        await db.SaveChangesAsync();
        var repair = new TvCatalogRepair(db, new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)));
        var request = new TvCatalogRepair.Request(series.Id, season.Id, duplicate.Id);
        var preview = await repair.RunAsync(request, null, default);
        Assert.NotNull(preview.Confirmation);
        var episode = db.Entities.Local.Single(row => row.ParentEntityId == duplicate.Id);
        if (conflict) episode.Title = "A different episode";
        else episode.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        var refused = await repair.RunAsync(request, preview.Confirmation, default);

        Assert.NotNull(refused.Blocker);
        Assert.False(duplicate.IsLibraryArchived);
        Assert.Equal(series.Id, duplicate.ParentEntityId);
        Assert.True(season.IsWanted);
    }

    private static (EntityRow Series, EntityRow Season, EntityRow Duplicate) Seed(PrismediaDbContext db) {
        var series = Add(db, EntityKind.VideoSeries, "Series", null, null);
        var season = Add(db, EntityKind.VideoSeason, "First season", series.Id, 1, wanted: true);
        var duplicate = Add(db, EntityKind.VideoSeason, season.Title, series.Id, 1, wanted: true);
        foreach (var id in new[] { season.Id, duplicate.Id }) {
            db.EntityExternalIds.Add(new() { Id = Guid.NewGuid(), EntityId = id, Provider = "fixture", Value = "season-1" });
        }
        var attached = Add(db, EntityKind.VideoEpisode, "The first episode", season.Id, 1);
        db.EntityFiles.Add(new() {
            Id = Guid.NewGuid(), EntityId = attached.Id, Path = "/library/show/first.mkv", Role = EntityFileRole.Source
        });
        Add(db, EntityKind.VideoEpisode, attached.Title, duplicate.Id, 1, wanted: true);
        return (series, season, duplicate);
    }

    private static EntityRow Add(PrismediaDbContext db, EntityKind kind, string title, Guid? parent, int? order, bool wanted = false)
        => db.Entities.Add(new EntityRow {
            Id = Guid.NewGuid(), KindCode = kind.ToCode(), Title = title, ParentEntityId = parent, SortOrder = order, IsWanted = wanted
        }).Entity;

    private static PrismediaDbContext CreateContext() => new(new DbContextOptionsBuilder<PrismediaDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}
