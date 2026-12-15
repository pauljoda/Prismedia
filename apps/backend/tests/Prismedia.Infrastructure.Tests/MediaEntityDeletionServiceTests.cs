using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Prismedia.Application.Acquisition;
using Prismedia.Application.Entities;
using Prismedia.Application.Files;
using Prismedia.Application.Jobs;
using Prismedia.Application.Jobs.Scanning;
using Prismedia.Application.Requests;
using Prismedia.Contracts.Acquisition;
using Prismedia.Contracts.Files;
using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Acquisition;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Files;
using Prismedia.Infrastructure.Jobs;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Queue;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// Exercises media-entity deletion over the real EF stores (in-memory provider): the descendant tree is
/// removed with the entity, only top-level source paths inside a watched root are deleted from disk,
/// monitors are torn down, acquisitions are handed to the teardown port, and the entity's provider
/// identities are suppressed so a monitored container never re-requests the deleted work.
/// </summary>
public sealed class MediaEntityDeletionServiceTests {
    [Fact]
    public async Task ExternalOwnershipRefusesDeletionBeforeClaimingOrRemovingTheEntity() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/external/movies", "External movies", true, true, false, false, false, false);
        var movieId = Guid.NewGuid();
        db.Entities.Add(NewEntity(movieId, EntityKind.Movie.ToCode(), "External movie"));
        db.EntityFiles.Add(NewSourceFile(movieId, "/external/movies/film.mkv"));
        db.ExternalLibraryMounts.Add(new ExternalLibraryMountRow { Id = Guid.NewGuid(), ConnectionId = Guid.NewGuid(), LibraryRootId = root.Id,
            RemoteRootId = "1", RemotePath = "/remote/movies", LocalPath = root.Path, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        var result = await CreateDeletionService(db, root, storage).DeleteAsync(movieId, true, default);
        Assert.False(result.Deleted);
        Assert.Equal(MediaEntityDeleteFailureKind.Conflict, result.FailureKind);
        Assert.Empty(storage.DeletedPaths);
        Assert.Null((await db.Entities.FindAsync(movieId))!.LifecycleClaimKind);
        Assert.Single(db.EntityFiles);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ActiveConnectedOwnershipRefusesDeletionBeforeClaimingTheEntity(bool reserved) {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/library/movies", "Movies", true, true, false, false, false, false);
        var movieId = Guid.NewGuid();
        db.Entities.Add(NewEntity(movieId, EntityKind.Movie.ToCode(), "Requested movie"));
        db.EntityFiles.Add(NewSourceFile(movieId, "/library/movies/film.mkv"));
        if (reserved) {
            db.FulfillmentReservations.Add(new FulfillmentReservationRow { Id = Guid.NewGuid(), OwnerId = Guid.NewGuid(),
                OwnerKind = FulfillmentOwnerKind.ExternalManager, ConnectionId = Guid.NewGuid(), EntityId = movieId, CreatedAt = DateTimeOffset.UtcNow });
        } else {
            db.ManagedRequests.Add(new ManagedRequestRow { Id = Guid.NewGuid(), ConnectionId = Guid.NewGuid(), EntityId = movieId,
                LibraryRootId = root.Id, Revision = 1, Phase = ManagedRequestPhase.AwaitingFiles,
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
        }
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        var result = await CreateDeletionService(db, root, storage).DeleteAsync(movieId, true, default);
        Assert.Equal(MediaEntityDeleteFailureKind.Conflict, result.FailureKind);
        Assert.Empty(storage.DeletedPaths);
        Assert.Null((await db.Entities.FindAsync(movieId))!.LifecycleClaimKind);
    }

    [Theory]
    [InlineData(EntityKind.Audio, true)]
    [InlineData(EntityKind.BookChapter, false)]
    [InlineData(EntityKind.Collection, false)]
    public void DeleteFilesGateUsesTheEntityKindRegistry(EntityKind kind, bool expected) {
        Assert.Equal(expected, MediaEntityDeletionService.IsDeletableKind(kind.ToCode()));
    }

    [Fact]
    public async Task DirectMovieDeletesItsFolderProvenanceInsteadOfRepeatingItsPayloadFile() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var movieId = Guid.NewGuid();
        db.Entities.Add(NewEntity(movieId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(movieId, "/media/movies/Arrival/Arrival.mkv"));
        db.EntitySources.Add(NewFolderSource(movieId, "/media/movies/Arrival"));
        await db.SaveChangesAsync();

        var storage = new RecordingStorage();
        var service = CreateDeletionService(db, root, storage);

        var result = await service.DeleteAsync(movieId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Equal(["/media/movies/Arrival"], storage.DeletedPaths);
        Assert.Equal(1, result.FilesDeleted);
    }

    [Fact]
    public async Task GeneratedComicDeletionRemovesManagedArchiveAndPreservesRetainedOrigin() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(
            Guid.NewGuid(),
            "/media/comics",
            "Comics",
            true,
            false,
            false,
            false,
            true,
            false);
        var generatedSources = new ManagedGeneratedSourceRoot("/data");
        var seriesId = Guid.NewGuid();
        var installmentId = Guid.NewGuid();
        var managedArchive = Path.Combine(
            generatedSources.AreaPath(ManagedGeneratedSourceRoot.ComicsArea),
            root.Id.ToString("N"),
            "chapter.cbz");
        db.Entities.AddRange(
            NewEntity(seriesId, EntityKind.ComicSeries.ToCode(), "Series"),
            NewEntity(installmentId, EntityKind.ComicInstallment.ToCode(), "Chapter 1", seriesId, 0));
        db.EntityFiles.Add(NewSourceFile(installmentId, managedArchive));
        db.EntitySources.AddRange(
            NewFolderSource(seriesId, "/media/comics/Series"),
            new EntitySourceRow {
                EntityId = installmentId,
                Code = EntitySourceCode.GeneratedFromFolder.ToCode(),
                Value = "/media/comics/Series/Chapter 1",
                UpdatedAt = DateTimeOffset.UtcNow
            });
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        var service = CreateDeletionService(db, root, storage, generatedSources);

        var result = await service.DeleteAsync(seriesId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Equal([managedArchive], storage.DeletedPaths);
        Assert.DoesNotContain("/media/comics/Series", storage.AttemptedPaths);
        Assert.DoesNotContain("/media/comics/Series/Chapter 1", storage.AttemptedPaths);
        Assert.Equal(1, result.FilesDeleted);
    }

    [Fact]
    public async Task DeleteFilesCancelsAndPurgesTheEntityRootedWorkflowBeforeRemovingTheEntity() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var movieId = Guid.NewGuid();
        var graphId = Guid.NewGuid();
        var runId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(NewEntity(movieId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(movieId, "/media/movies/Arrival/Arrival.mkv"));
        db.JobGraphs.Add(new JobGraphRow {
            Id = graphId,
            Origin = JobGraphOrigin.Interactive,
            Status = JobGraphStatus.Running,
            DisplayName = "Arrival",
            RootRunId = runId,
            RootEntityKind = EntityKind.Movie.ToCode(),
            RootEntityId = movieId.ToString(),
            CreatedAt = now,
            UpdatedAt = now
        });
        db.JobRuns.Add(new JobRunRow {
            Id = runId,
            GraphId = graphId,
            Type = JobType.ReconcileEntity,
            Status = JobRunStatus.Running,
            TargetEntityKind = EntityKind.Movie.ToCode(),
            TargetEntityId = movieId.ToString(),
            LockedAt = now,
            LockedBy = "test-worker",
            AvailableAt = now,
            CreatedAt = now
        });
        await db.SaveChangesAsync();
        var service = new MediaEntityDeletionService(
            db,
            new FakeRoots(root),
            new RecordingStorage(),
            new RecordingSuppressions(),
            new RecordingAcquisitions([]),
            new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance,
            graphs: new JobGraphService(db));

        var result = await service.DeleteAsync(movieId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Empty(await db.JobGraphs.ToArrayAsync());
        Assert.Empty(await db.JobRuns.ToArrayAsync());
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == movieId));
    }

    [Fact]
    public async Task SeriesAndSeasonFolderProvenanceSelectTheTopLevelManagedFolder() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var seriesId = Guid.NewGuid();
        var seasonId = Guid.NewGuid();
        var episodeId = Guid.NewGuid();
        db.Entities.AddRange(
            NewEntity(seriesId, EntityKind.VideoSeries.ToCode(), "Example Show"),
            NewEntity(seasonId, EntityKind.VideoSeason.ToCode(), "Season 1", seriesId),
            NewEntity(episodeId, EntityKind.VideoEpisode.ToCode(), "Episode 1", seasonId));
        db.EntitySources.AddRange(
            NewFolderSource(seriesId, "/media/tv/Example Show"),
            NewFolderSource(seasonId, "/media/tv/Example Show/Season 01"));
        db.EntityFiles.Add(NewSourceFile(episodeId, "/media/tv/Example Show/Season 01/Example Show S01E01.mkv"));
        await db.SaveChangesAsync();

        var storage = new RecordingStorage();
        var service = CreateDeletionService(db, root, storage);

        var result = await service.DeleteAsync(seriesId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Equal(["/media/tv/Example Show"], storage.DeletedPaths);
    }

    [Fact]
    public async Task EmptyManagedFolderRemainsExplicitlyDeletable() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var seriesId = Guid.NewGuid();
        db.Entities.Add(NewEntity(seriesId, EntityKind.VideoSeries.ToCode(), "Empty Show"));
        db.EntitySources.Add(NewFolderSource(seriesId, "/media/tv/Empty Show"));
        await db.SaveChangesAsync();

        var storage = new RecordingStorage();
        var service = CreateDeletionService(db, root, storage);

        var result = await service.DeleteAsync(seriesId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Equal(["/media/tv/Empty Show"], storage.DeletedPaths);
    }

    [Fact]
    public async Task UnrelatedPayloadOrFolderWithinManagedFolderBlocksDeletion() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var movieId = Guid.NewGuid();
        var unrelatedId = Guid.NewGuid();
        db.Entities.AddRange(
            NewEntity(movieId, EntityKind.Movie.ToCode(), "Arrival"),
            NewEntity(unrelatedId, EntityKind.Video.ToCode(), "Unrelated"));
        db.EntityFiles.AddRange(
            NewSourceFile(movieId, "/media/movies/Arrival/Arrival.mkv"),
            NewSourceFile(unrelatedId, "/media/movies/Arrival/Extras/featurette.mkv"));
        db.EntitySources.AddRange(
            NewFolderSource(movieId, "/media/movies/Arrival"),
            NewFolderSource(unrelatedId, "/media/movies/Arrival/Extras"));
        await db.SaveChangesAsync();

        var storage = new RecordingStorage();
        var service = CreateDeletionService(db, root, storage);

        var result = await service.DeleteAsync(movieId, deleteFiles: true, CancellationToken.None);

        Assert.False(result.Deleted);
        Assert.Equal(MediaEntityDeleteFailureKind.Conflict, result.FailureKind);
        Assert.Empty(storage.AttemptedPaths);
        Assert.NotNull(await db.Entities.SingleOrDefaultAsync(row => row.Id == movieId));
    }

    [Fact]
    public async Task AncestorFolderProvenanceDoesNotBlockDeletingSelectedDescendantPayload() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var seriesId = Guid.NewGuid();
        var episodeId = Guid.NewGuid();
        db.Entities.AddRange(
            NewEntity(seriesId, EntityKind.VideoSeries.ToCode(), "Example Show"),
            NewEntity(episodeId, EntityKind.VideoEpisode.ToCode(), "Episode 1", seriesId));
        db.EntitySources.Add(NewFolderSource(seriesId, "/media/tv/Example Show"));
        db.EntityFiles.Add(NewSourceFile(episodeId, "/media/tv/Example Show/Example Show S01E01.mkv"));
        await db.SaveChangesAsync();

        var storage = new RecordingStorage();
        var service = CreateDeletionService(db, root, storage);

        var result = await service.DeleteAsync(episodeId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Equal(["/media/tv/Example Show/Example Show S01E01.mkv"], storage.DeletedPaths);
        Assert.NotNull(await db.Entities.SingleOrDefaultAsync(row => row.Id == seriesId));
    }

    [Fact]
    public async Task FolderProvenanceDoesNotMakeAnEntitySourceBackedOrFulfilled() {
        await using var db = CreateContext();
        var entityId = Guid.NewGuid();
        db.Entities.Add(NewEntity(entityId, EntityKind.Movie.ToCode(), "Folder only"));
        db.EntitySources.Add(NewFolderSource(entityId, "/media/movies/Folder only"));
        await db.SaveChangesAsync();

        var sourceBacked = await new EfEntitySourceOwnershipProjection(db).ResolveAsync(
            [entityId], CancellationToken.None);
        var fulfilled = await new EfEntityFulfillmentProjection(db).ResolveAsync(
            [entityId], CancellationToken.None);

        Assert.Empty(sourceBacked);
        Assert.Empty(fulfilled);
    }

    [Fact]
    public async Task DeletesTheTreeItsFilesAndTearsDownAcquisitionState() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        // The paused monitor marks an unmonitored tree: full removal, and the stale row goes with it.
        var (seriesId, seasonId, episodeId) = await SeedSeriesTreeAsync(db, root.Path, MonitorStatus.Paused);

        var storage = new RecordingStorage();
        var suppressions = new RecordingSuppressions();
        var acquisitions = new RecordingAcquisitions([seasonId]);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, suppressions, acquisitions, new NullJobQueue(),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(seriesId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        // Only the series folder is deleted — it subsumes the season folder and episode file.
        Assert.Equal(["/media/tv/Clifford the Big Red Dog"], storage.DeletedPaths);
        Assert.Equal(1, result.FilesDeleted);
        Assert.Empty(await db.Entities.Where(row => row.Id == seriesId || row.Id == seasonId || row.Id == episodeId).ToArrayAsync());
        Assert.Empty(await db.Monitors.ToArrayAsync());
        Assert.Contains(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"), acquisitions.Deleted);
        Assert.Contains("tmdb:8379", suppressions.Suppressed);
    }

    [Theory]
    [InlineData(MonitorStatus.Paused)]
    [InlineData(MonitorStatus.Active)]
    public async Task LibraryOnlyDeletionIsRejectedWithoutDiskOrLifecycleMutation(MonitorStatus monitorStatus) {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var (seriesId, _, _) = await SeedSeriesTreeAsync(db, root.Path, monitorStatus);
        var monitor = await db.Monitors.SingleAsync(row => row.EntityId == seriesId);
        monitor.AcquisitionId = RecordingAcquisitions.AcquisitionId;
        db.Acquisitions.Add(new AcquisitionRow {
            Id = RecordingAcquisitions.AcquisitionId,
            EntityId = seriesId,
            Kind = EntityKind.VideoSeries,
            Status = AcquisitionStatus.Imported,
            Title = "Clifford the Big Red Dog",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var entityIds = await db.Entities.AsNoTracking().Select(row => row.Id).OrderBy(value => value).ToArrayAsync();
        var fileIds = await db.EntityFiles.AsNoTracking().Select(row => row.Id).OrderBy(value => value).ToArrayAsync();
        var monitorState = await db.Monitors.AsNoTracking()
            .Select(row => new { row.Id, row.EntityId, row.AcquisitionId, row.Status })
            .SingleAsync();
        var acquisitionState = await db.Acquisitions.AsNoTracking()
            .Select(row => new { row.Id, row.Status, row.TeardownIntent })
            .SingleAsync();

        var storage = new RecordingStorage();
        var acquisitions = new RecordingAcquisitions([seriesId]);
        var suppressions = new RecordingSuppressions();
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, suppressions, acquisitions,
            new NullJobQueue(),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(seriesId, deleteFiles: false, CancellationToken.None);

        Assert.False(result.Deleted);
        Assert.Equal(MediaEntityDeleteFailureKind.NotDeletable, result.FailureKind);
        Assert.Contains("Library-only", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(storage.AttemptedPaths);
        Assert.Equal(entityIds, await db.Entities.AsNoTracking().Select(row => row.Id).OrderBy(value => value).ToArrayAsync());
        Assert.Equal(fileIds, await db.EntityFiles.AsNoTracking().Select(row => row.Id).OrderBy(value => value).ToArrayAsync());
        Assert.Equal(
            monitorState,
            await db.Monitors.AsNoTracking()
                .Select(row => new { row.Id, row.EntityId, row.AcquisitionId, row.Status })
                .SingleAsync());
        Assert.Equal(
            acquisitionState,
            await db.Acquisitions.AsNoTracking()
                .Select(row => new { row.Id, row.Status, row.TeardownIntent })
                .SingleAsync());
        Assert.Empty(acquisitions.ClaimedTeardowns);
        Assert.Empty(acquisitions.ConfirmedTransferRemovals);
        Assert.Empty(acquisitions.Deleted);
        Assert.Empty(acquisitions.Reacquired);
        Assert.Empty(suppressions.SuppressedIdentities);
    }

    [Fact]
    public async Task ActivelyMonitoredSeasonWithAwaitingSelectionAcquisitionIsFullyRemoved() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var (seriesId, seasonId, episodeId) = await SeedSeriesTreeAsync(db, root.Path, MonitorStatus.Active);
        db.Monitors.Add(new MonitorRow {
            Id = Guid.NewGuid(),
            Kind = EntityKind.VideoSeason,
            AcquisitionId = RecordingAcquisitions.AcquisitionId,
            EntityId = seasonId,
            Status = MonitorStatus.Active,
            Title = "Season 1",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        db.Monitors.Add(new MonitorRow {
            Id = Guid.NewGuid(),
            Kind = EntityKind.VideoSeason,
            AcquisitionId = RecordingAcquisitions.OlderAcquisitionId,
            Status = MonitorStatus.Paused,
            Title = "Old Season 1 request",
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
            UpdatedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        db.EntityExternalIds.Add(new EntityExternalIdRow {
            Id = Guid.NewGuid(), EntityId = seasonId, Provider = " TMDBSEASON ", Value = " 8379:1 ",
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var storage = new RecordingStorage();
        var suppressions = new RecordingSuppressions();
        var acquisitions = new RecordingAcquisitions([seasonId], db);
        acquisitions.AcquisitionIdsByEntity[seasonId] = [
            RecordingAcquisitions.AcquisitionId,
            RecordingAcquisitions.OlderAcquisitionId
        ];
        acquisitions.IneligibleReacquireIds.Add(RecordingAcquisitions.AcquisitionId);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, suppressions, acquisitions,
            new NullJobQueue(),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        // An explicit delete owns the whole selected season even when its active acquisition is in a
        // non-imported state such as AwaitingSelection. Monitoring must not turn removal into reacquisition.
        var result = await service.DeleteAsync(seasonId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.False(result.Reverted);
        Assert.Equal(["/media/tv/Clifford the Big Red Dog/Season 01"], storage.DeletedPaths);
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == seasonId));
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == episodeId));
        Assert.NotNull(await db.Entities.SingleOrDefaultAsync(row => row.Id == seriesId));
        var monitors = await db.Monitors.ToArrayAsync();
        Assert.Contains(monitors, monitor => monitor.EntityId == seriesId && monitor.Status == MonitorStatus.Active);
        Assert.DoesNotContain(monitors, monitor => monitor.EntityId == seasonId);
        Assert.DoesNotContain(monitors, monitor => monitor.AcquisitionId == RecordingAcquisitions.AcquisitionId);
        Assert.DoesNotContain(monitors, monitor => monitor.AcquisitionId == RecordingAcquisitions.OlderAcquisitionId);
        Assert.Empty(acquisitions.Reacquired);
        Assert.Equal(
            [RecordingAcquisitions.AcquisitionId, RecordingAcquisitions.OlderAcquisitionId],
            acquisitions.Deleted.Order().ToArray());
        Assert.Contains("tmdbseason:8379:1", suppressions.Suppressed);
    }

    [Fact]
    public async Task FullDeleteOverridesActiveDescendantReacquisitionState() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var (_, seasonId, episodeId) = await SeedSeriesTreeAsync(db, root.Path, MonitorStatus.Active);
        db.Monitors.Add(new MonitorRow {
            Id = Guid.NewGuid(),
            Kind = EntityKind.VideoSeason,
            EntityId = seasonId,
            Status = MonitorStatus.Active,
            Title = "Season 1",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        db.Monitors.Add(new MonitorRow {
            Id = Guid.NewGuid(),
            Kind = EntityKind.VideoEpisode,
            EntityId = episodeId,
            Status = MonitorStatus.Active,
            Title = "Little Clifford",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        var acquisitions = new RecordingAcquisitions([seasonId, episodeId]);
        acquisitions.AcquisitionIdsByEntity[seasonId] = [RecordingAcquisitions.AcquisitionId];
        acquisitions.AcquisitionIdsByEntity[episodeId] = [RecordingAcquisitions.ActiveAcquisitionId];
        acquisitions.IneligibleReacquireIds.Add(RecordingAcquisitions.ActiveAcquisitionId);
        var jobs = new NullJobQueue(hasPending: false);
        var cacheRoot = Path.Combine(Path.GetTempPath(), "prismedia-delete-tests", Guid.NewGuid().ToString());
        var cacheDirectory = Path.Combine(cacheRoot, "cache", "videos", seasonId.ToString());
        var cacheFile = Path.Combine(cacheDirectory, "preview.m3u8");
        Directory.CreateDirectory(cacheDirectory);
        await File.WriteAllTextAsync(cacheFile, "still owned by the imported entity");
        try {
            var service = new MediaEntityDeletionService(
                db, new FakeRoots(root), storage, new RecordingSuppressions(), acquisitions,
                jobs,
                new Prismedia.Infrastructure.Media.Processing.AssetPathService(cacheRoot),
                new EfEntityHierarchyReader(db),
                NullLogger<MediaEntityDeletionService>.Instance);

            var result = await service.DeleteAsync(seasonId, deleteFiles: true, CancellationToken.None);

            Assert.True(result.Deleted);
            Assert.False(result.Reverted);
            Assert.Equal(["/media/tv/Clifford the Big Red Dog/Season 01"], storage.DeletedPaths);
            Assert.False(File.Exists(cacheFile));
            Assert.Empty(await db.EntityFiles
                .Where(file => file.EntityId == seasonId || file.EntityId == episodeId)
                .ToArrayAsync());
            Assert.Empty(await db.Entities
                .Where(entity => entity.Id == seasonId || entity.Id == episodeId)
                .ToArrayAsync());
            Assert.Single(await db.Monitors.Where(monitor => monitor.EntityId != seasonId && monitor.EntityId != episodeId).ToArrayAsync());
            Assert.Equal(
                [RecordingAcquisitions.AcquisitionId, RecordingAcquisitions.ActiveAcquisitionId],
                acquisitions.Deleted.Order().ToArray());
            Assert.Empty(acquisitions.Reacquired);
            Assert.Contains(jobs.Enqueued, job => job.Type == JobType.ScanLibrary);
        } finally {
            Directory.Delete(cacheRoot, recursive: true);
        }
    }

    [Fact]
    public async Task UnavailableDownloadClientDoesNotBlockExplicitFullEntityDeletion() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var (seriesId, seasonId, _) = await SeedSeriesTreeAsync(db, root.Path, MonitorStatus.Paused);
        var entityIds = await db.Entities.Select(row => row.Id).OrderBy(value => value).ToArrayAsync();
        var sourceFileIds = await db.EntityFiles.Select(row => row.Id).OrderBy(value => value).ToArrayAsync();
        var monitorIds = await db.Monitors.Select(row => row.Id).OrderBy(value => value).ToArrayAsync();
        var storage = new RecordingStorage();
        var suppressions = new RecordingSuppressions();
        var acquisitions = new RecordingAcquisitions([seasonId]);
        acquisitions.TransferRemovalFailureIds.Add(RecordingAcquisitions.AcquisitionId);
        var jobs = new NullJobQueue(hasPending: false);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, suppressions, acquisitions, jobs,
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(seriesId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Equal([RecordingAcquisitions.AcquisitionId], acquisitions.DiscardedTransferRemovals);
        Assert.Empty(acquisitions.ConfirmedTransferRemovals);
        Assert.NotEmpty(storage.AttemptedPaths);
        Assert.Empty(await db.Entities.Where(row => entityIds.Contains(row.Id)).ToArrayAsync());
        Assert.Empty(await db.EntityFiles.Where(row => sourceFileIds.Contains(row.Id)).ToArrayAsync());
        Assert.Empty(await db.Monitors.Where(row => monitorIds.Contains(row.Id)).ToArrayAsync());
        Assert.Equal([RecordingAcquisitions.AcquisitionId], acquisitions.Deleted);
        Assert.Empty(acquisitions.Reacquired);
        Assert.Contains(jobs.Enqueued, job => job.Type == JobType.ScanLibrary);
    }

    [Fact]
    public async Task UnavailableDownloadClientDoesNotBlockMonitoredFullEntityDeletion() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var entityId = Guid.NewGuid();
        var monitorId = Guid.NewGuid();
        var sourceFileId = Guid.NewGuid();
        db.Entities.Add(NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(new EntityFileRow {
            Id = sourceFileId,
            EntityId = entityId,
            Role = EntityFileRole.Source,
            Path = "/media/movies/Arrival/Arrival.mkv",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        db.Monitors.Add(new MonitorRow {
            Id = monitorId,
            Kind = EntityKind.Movie,
            EntityId = entityId,
            Status = MonitorStatus.Active,
            Title = "Arrival",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        var suppressions = new RecordingSuppressions();
        var acquisitions = new RecordingAcquisitions([entityId]);
        acquisitions.TransferRemovalFailureIds.Add(RecordingAcquisitions.AcquisitionId);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, suppressions, acquisitions, new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Equal([RecordingAcquisitions.AcquisitionId], acquisitions.DiscardedTransferRemovals);
        Assert.Empty(acquisitions.ConfirmedTransferRemovals);
        Assert.NotEmpty(storage.AttemptedPaths);
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == entityId));
        Assert.Null(await db.EntityFiles.SingleOrDefaultAsync(row => row.Id == sourceFileId));
        Assert.Null(await db.Monitors.SingleOrDefaultAsync(row => row.Id == monitorId));
        Assert.Equal([RecordingAcquisitions.AcquisitionId], acquisitions.Deleted);
        Assert.Empty(acquisitions.Reacquired);
    }

    [Fact]
    public async Task StorageFailureLeavesFullRemovalClaimedAndRetryCompletesIt() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var entityId = Guid.NewGuid();
        var monitorId = Guid.NewGuid();
        var path = "/media/movies/Arrival/Arrival.mkv";
        db.Entities.Add(NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(entityId, path));
        db.Monitors.Add(new MonitorRow {
            Id = monitorId,
            Kind = EntityKind.Movie,
            EntityId = entityId,
            AcquisitionId = RecordingAcquisitions.AcquisitionId,
            Status = MonitorStatus.Active,
            Title = "Arrival",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        storage.FailPaths.Add(path);
        var acquisitions = new RecordingAcquisitions([entityId], db);
        var jobs = new NullJobQueue(hasPending: false);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, new RecordingSuppressions(), acquisitions, jobs,
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var failed = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.False(failed.Deleted);
        Assert.Equal(MediaEntityDeleteFailureKind.Conflict, failed.FailureKind);
        Assert.Equal(MonitorStatus.DeletingFiles, (await db.Monitors.SingleAsync(row => row.Id == monitorId)).Status);
        Assert.Equal(AcquisitionTeardownIntent.Remove, acquisitions.TeardownClaims[RecordingAcquisitions.AcquisitionId]);
        Assert.Equal([RecordingAcquisitions.AcquisitionId], acquisitions.DiscardedTransferRemovals);
        Assert.Empty(acquisitions.Reacquired);
        Assert.Empty(jobs.Enqueued);
        Assert.NotNull(await db.EntityFiles.SingleOrDefaultAsync(row => row.EntityId == entityId));
        var claimedEntity = await db.Entities.SingleAsync(row => row.Id == entityId);
        Assert.Equal(EntityLifecycleClaimKind.DeletingFiles, claimedEntity.LifecycleClaimKind);
        Assert.NotNull(claimedEntity.LifecycleClaimId);
        Assert.NotNull(claimedEntity.LifecycleClaimedAt);

        storage.FailPaths.Clear();
        var retried = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(retried.Deleted);
        Assert.False(retried.Reverted);
        Assert.Null(await db.Monitors.SingleOrDefaultAsync(row => row.Id == monitorId));
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == entityId));
        Assert.Empty(acquisitions.Reacquired);
        Assert.Equal([RecordingAcquisitions.AcquisitionId], acquisitions.Deleted);
        Assert.Equal(
            [RecordingAcquisitions.AcquisitionId, RecordingAcquisitions.AcquisitionId],
            acquisitions.DiscardedTransferRemovals);
    }

    [Fact]
    public async Task DeleteFilesTearsDownInFlightUpgradeChildAndClearsStableMonitorPointer() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var entityId = Guid.NewGuid();
        var monitorId = Guid.NewGuid();
        var parentAcquisitionId = RecordingAcquisitions.AcquisitionId;
        var upgradeChildId = RecordingAcquisitions.ActiveAcquisitionId;
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(entityId, "/media/movies/Arrival/Arrival.mkv"));
        db.Acquisitions.AddRange(
            new AcquisitionRow {
                Id = parentAcquisitionId,
                EntityId = entityId,
                Kind = EntityKind.Movie,
                Status = AcquisitionStatus.Imported,
                Title = "Arrival",
                ExternalIdsJson = "{}",
                SourceUrlsJson = "[]",
                CreatedAt = now.AddDays(-1),
                UpdatedAt = now.AddDays(-1)
            },
            new AcquisitionRow {
                Id = upgradeChildId,
                UpgradeOfAcquisitionId = parentAcquisitionId,
                Kind = EntityKind.Movie,
                Status = AcquisitionStatus.Queued,
                Title = "Arrival upgrade",
                ExternalIdsJson = "{}",
                SourceUrlsJson = "[]",
                CreatedAt = now,
                UpdatedAt = now
            });
        db.Monitors.Add(new MonitorRow {
            Id = monitorId,
            Kind = EntityKind.Movie,
            EntityId = entityId,
            AcquisitionId = parentAcquisitionId,
            UpgradeChildAcquisitionId = upgradeChildId,
            Status = MonitorStatus.Active,
            Title = "Arrival",
            CreatedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();
        var acquisitions = new RecordingAcquisitions([entityId], db);
        acquisitions.AcquisitionIdsByEntity[entityId] = [parentAcquisitionId, upgradeChildId];
        var service = new MediaEntityDeletionService(
            db,
            new FakeRoots(root),
            new RecordingStorage(),
            new RecordingSuppressions(),
            acquisitions,
            new NullJobQueue(),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Contains((parentAcquisitionId, AcquisitionTeardownIntent.Remove), acquisitions.ClaimedTeardowns);
        Assert.Contains((upgradeChildId, AcquisitionTeardownIntent.Remove), acquisitions.ClaimedTeardowns);
        Assert.Contains(parentAcquisitionId, acquisitions.DiscardedTransferRemovals);
        Assert.Contains(upgradeChildId, acquisitions.DiscardedTransferRemovals);
        Assert.Contains(parentAcquisitionId, acquisitions.Deleted);
        Assert.Contains(upgradeChildId, acquisitions.Deleted);
        Assert.Null(await db.Monitors.SingleOrDefaultAsync(row => row.Id == monitorId));
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == entityId));
    }

    [Fact]
    public async Task CanonicalStorageNotFoundIsIdempotentSuccessOnCrashRetry() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var entityId = Guid.NewGuid();
        var path = "/media/movies/Arrival/Arrival.mkv";
        db.Entities.Add(NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(entityId, path));
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        storage.NotFoundPaths.Add(path);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, new RecordingSuppressions(), new RecordingAcquisitions([]),
            new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Equal(1, result.FilesDeleted);
        Assert.Equal([path], storage.AttemptedPaths);
        Assert.Empty(await db.Entities.Where(row => row.Id == entityId).ToArrayAsync());
    }

    [Fact]
    public async Task ComicPageManifestsDeleteOnlyTheirOwningArchive() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/books", "Books", true, true, false, false, false, false);
        var installmentId = Guid.NewGuid();
        var archive = "/media/books/Comic/Volume 1.cbz";
        db.Entities.Add(NewEntity(installmentId, EntityKind.ComicInstallment.ToCode(), "Chapter 1"));
        db.ComicInstallmentDetails.Add(new ComicInstallmentDetailRow {
            EntityId = installmentId,
            InstallmentKind = ComicInstallmentKind.Chapter,
            PageCount = 1
        });
        db.EntityFiles.Add(NewSourceFile(installmentId, archive));
        db.EntityPageManifests.Add(new EntityPageManifestRow {
            EntityId = installmentId,
            Direction = PageReadingDirection.LeftToRight,
            DefaultMode = ReaderMode.Paged,
            SourceSignature = "source:v1",
            UpdatedAt = DateTimeOffset.UtcNow
        });
        db.EntityPageEntries.Add(new EntityPageEntryRow {
            EntityId = installmentId,
            Ordinal = 0,
            ArchiveMember = "001.jpg",
            MimeType = "image/jpeg",
            PageType = PageType.Story
        });
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, new RecordingSuppressions(), new RecordingAcquisitions([]),
            new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(installmentId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Equal([archive], storage.DeletedPaths);
        Assert.Empty(await db.Entities.Where(row => row.Id == installmentId).ToArrayAsync());
        Assert.Empty(await db.EntityPageEntries.ToArrayAsync());
    }

    [Fact]
    public async Task SharedDeletionRootRefusesOutsideOwnedMediaBeforeTouchingDisk() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/mixed", "Mixed", true, true, false, false, false, false);
        var galleryId = Guid.NewGuid();
        var movieId = Guid.NewGuid();
        var sharedFolder = "/media/mixed/shared";
        db.Entities.AddRange(
            NewEntity(galleryId, EntityKind.Gallery.ToCode(), "Gallery"),
            NewEntity(movieId, EntityKind.Movie.ToCode(), "Movie"));
        db.EntityFiles.AddRange(
            NewSourceFile(galleryId, sharedFolder),
            NewSourceFile(movieId, $"{sharedFolder}/movie.mkv"));
        var monitorId = Guid.NewGuid();
        db.Monitors.Add(new MonitorRow {
            Id = monitorId,
            Kind = EntityKind.Gallery,
            EntityId = galleryId,
            Status = MonitorStatus.Active,
            Title = "Gallery",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        var acquisitions = new RecordingAcquisitions([galleryId]);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, new RecordingSuppressions(), acquisitions,
            new NullJobQueue(),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(galleryId, deleteFiles: true, CancellationToken.None);

        Assert.False(result.Deleted);
        Assert.Equal(MediaEntityDeleteFailureKind.Conflict, result.FailureKind);
        Assert.Contains("owned by Entity", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(storage.AttemptedPaths);
        Assert.Empty(acquisitions.ClaimedTeardowns);
        Assert.Equal(MonitorStatus.Active, (await db.Monitors.SingleAsync(row => row.Id == monitorId)).Status);
        Assert.Equal(2, await db.Entities.CountAsync());
        Assert.Equal(2, await db.EntityFiles.CountAsync());
    }

    [Fact]
    public async Task StructuralAncestorFolderMayContainADeletedChildSource() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/images", "Images", true, true, false, false, false, false);
        var galleryId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var galleryFolder = "/media/images/Gallery";
        var imagePath = $"{galleryFolder}/one.jpg";
        db.Entities.AddRange(
            NewEntity(galleryId, EntityKind.Gallery.ToCode(), "Gallery"),
            NewEntity(imageId, EntityKind.Image.ToCode(), "One", galleryId));
        db.EntityFiles.AddRange(
            NewSourceFile(galleryId, galleryFolder),
            NewSourceFile(imageId, imagePath));
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, new RecordingSuppressions(), new RecordingAcquisitions([]),
            new NullJobQueue(),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(imageId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Equal([imagePath], storage.DeletedPaths);
        Assert.NotNull(await db.Entities.SingleOrDefaultAsync(row => row.Id == galleryId));
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == imageId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BulkDeleteCollapsesSeriesAndSeasonToTheTopmostRootRegardlessOfOrder(
        bool descendantFirst) {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var seriesId = Guid.NewGuid();
        var seasonId = Guid.NewGuid();
        var seriesPath = "/media/tv/Show";
        db.Entities.AddRange(
            NewEntity(seriesId, EntityKind.VideoSeries.ToCode(), "Show"),
            NewEntity(seasonId, EntityKind.VideoSeason.ToCode(), "Season 1", seriesId));
        db.EntityFiles.AddRange(
            NewSourceFile(seriesId, seriesPath),
            NewSourceFile(seasonId, $"{seriesPath}/Season 01"));
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, new RecordingSuppressions(), new RecordingAcquisitions([]),
            new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);
        var selected = descendantFirst ? new[] { seasonId, seriesId } : [seriesId, seasonId];

        var result = await service.DeleteManyAsync(selected, deleteFiles: true, CancellationToken.None);

        Assert.Equal(2, result.Deleted);
        Assert.Equal(1, result.FilesDeleted);
        Assert.Empty(result.Failures);
        Assert.Equal([seriesPath], storage.DeletedPaths);
        Assert.Empty(await db.Entities.Where(row => row.Id == seriesId || row.Id == seasonId).ToArrayAsync());
    }

    [Fact]
    public async Task BulkDeleteCollapsesAlbumAndTrackToOnePhysicalOperation() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/music", "Music", true, false, false, true, false, false);
        var albumId = Guid.NewGuid();
        var trackId = Guid.NewGuid();
        var albumPath = "/media/music/Artist/Album";
        db.Entities.AddRange(
            NewEntity(albumId, EntityKind.AudioLibrary.ToCode(), "Album"),
            NewEntity(trackId, EntityKind.AudioTrack.ToCode(), "Track 1", albumId));
        db.EntityFiles.AddRange(
            NewSourceFile(albumId, albumPath),
            NewSourceFile(trackId, $"{albumPath}/01.flac"));
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, new RecordingSuppressions(), new RecordingAcquisitions([]),
            new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteManyAsync([trackId, albumId], true, CancellationToken.None);

        Assert.Equal(2, result.Deleted);
        Assert.Empty(result.Failures);
        Assert.Equal([albumPath], storage.DeletedPaths);
    }

    [Fact]
    public async Task BulkDeleteCountsDuplicateSelectionsOnce() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var movieId = Guid.NewGuid();
        var moviePath = "/media/movies/Arrival";
        db.Entities.Add(NewEntity(movieId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(movieId, moviePath));
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, new RecordingSuppressions(), new RecordingAcquisitions([]),
            new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteManyAsync([movieId, movieId], true, CancellationToken.None);

        Assert.Equal(1, result.Deleted);
        Assert.Empty(result.Failures);
        Assert.Equal([moviePath], storage.DeletedPaths);
    }

    [Fact]
    public async Task BulkDeleteCountsSelectedMonitoredChildAsCoveredByFullRootRemoval() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var seriesId = Guid.NewGuid();
        var seasonId = Guid.NewGuid();
        var seriesPath = "/media/tv/Show";
        db.Entities.AddRange(
            NewEntity(seriesId, EntityKind.VideoSeries.ToCode(), "Show"),
            NewEntity(seasonId, EntityKind.VideoSeason.ToCode(), "Season 1", seriesId));
        db.EntityFiles.AddRange(
            NewSourceFile(seriesId, seriesPath),
            NewSourceFile(seasonId, $"{seriesPath}/Season 01"));
        db.Monitors.Add(new MonitorRow {
            Id = Guid.NewGuid(),
            Kind = EntityKind.VideoSeason,
            EntityId = seasonId,
            Status = MonitorStatus.Active,
            Title = "Season 1",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), new RecordingStorage(), new RecordingSuppressions(), new RecordingAcquisitions([]),
            new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteManyAsync([seasonId, seriesId], true, CancellationToken.None);

        Assert.Equal(2, result.Deleted);
        Assert.Equal(0, result.Reverted);
        Assert.Empty(result.Failures);
        Assert.Empty(await db.Entities.Where(row => row.Id == seriesId || row.Id == seasonId).ToArrayAsync());
        Assert.Empty(await db.EntityFiles.Where(row => row.EntityId == seriesId || row.EntityId == seasonId).ToArrayAsync());
    }

    [Fact]
    public async Task EntityOnlyMonitorStaysFrozenAfterStorageFailureThenIsRemovedOnRetry() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var entityId = Guid.NewGuid();
        var monitorId = Guid.NewGuid();
        var path = "/media/movies/Arrival/Arrival.mkv";
        db.Entities.Add(NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(entityId, path));
        db.Monitors.Add(new MonitorRow {
            Id = monitorId,
            Kind = EntityKind.Movie,
            EntityId = entityId,
            Status = MonitorStatus.Active,
            Title = "Arrival",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        storage.FailPaths.Add(path);
        var jobs = new NullJobQueue(hasPending: false);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, new RecordingSuppressions(), new RecordingAcquisitions([]), jobs,
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var failed = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.False(failed.Deleted);
        Assert.Equal(MonitorStatus.DeletingFiles, (await db.Monitors.SingleAsync(row => row.Id == monitorId)).Status);
        Assert.Empty(jobs.Enqueued);

        storage.FailPaths.Clear();
        var retried = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(retried.Deleted);
        Assert.Null(await db.Monitors.SingleOrDefaultAsync(row => row.Id == monitorId));
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == entityId));
    }

    [Fact]
    public async Task ReconciliationScanQueuesOnlyAfterFullEntityRemovalCommits() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var entityId = Guid.NewGuid();
        db.Entities.Add(NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(entityId, "/media/movies/Arrival/Arrival.mkv"));
        db.Monitors.Add(new MonitorRow {
            Id = Guid.NewGuid(), Kind = EntityKind.Movie, EntityId = entityId,
            Status = MonitorStatus.Active, Title = "Arrival",
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var jobs = new NullJobQueue(hasPending: false);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), new RecordingStorage(), new RecordingSuppressions(),
            new RecordingAcquisitions([]), jobs,
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == entityId));
        Assert.Contains(jobs.Enqueued, job => job.Type == JobType.ScanLibrary);
    }

    [Fact]
    public async Task FullRemovalDeletesActiveMonitorBeforeScanQueues() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var entityId = Guid.NewGuid();
        var monitorId = Guid.NewGuid();
        db.Entities.Add(NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(entityId, "/media/movies/Arrival/Arrival.mkv"));
        db.Monitors.Add(new MonitorRow {
            Id = monitorId,
            Kind = EntityKind.Movie,
            EntityId = entityId,
            Status = MonitorStatus.Active,
            Title = "Arrival",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var jobs = new NullJobQueue(hasPending: false);
        var service = new MediaEntityDeletionService(
            db,
            new FakeRoots(root),
            new RecordingStorage(),
            new RecordingSuppressions(),
            new RecordingAcquisitions([]),
            jobs,
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.False(result.Reverted);
        Assert.Null(await db.Entities.AsNoTracking().SingleOrDefaultAsync(row => row.Id == entityId));
        Assert.Null(await db.Monitors.AsNoTracking().SingleOrDefaultAsync(row => row.Id == monitorId));
        Assert.Contains(jobs.Enqueued, job => job.Type == JobType.ScanLibrary);
    }

    [Fact]
    public async Task ReconciliationScanFailureDoesNotMisreportAnAlreadyCommittedDeletion() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var entityId = Guid.NewGuid();
        db.Entities.Add(NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(entityId, "/media/movies/Arrival/Arrival.mkv"));
        await db.SaveChangesAsync();
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), new RecordingStorage(), new RecordingSuppressions(),
            new RecordingAcquisitions([]), new NullJobQueue(hasPending: false, throwOnEnqueue: true),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Empty(await db.Entities.Where(row => row.Id == entityId).ToArrayAsync());
        Assert.Empty(await db.EntityFiles.Where(row => row.EntityId == entityId).ToArrayAsync());
    }

    [Fact]
    public async Task FullRemovalDoesNotDependOnReacquisitionEligibility() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var entityId = Guid.NewGuid();
        var monitorId = Guid.NewGuid();
        db.Entities.Add(NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(entityId, "/media/movies/Arrival/Arrival.mkv"));
        db.Monitors.Add(new MonitorRow {
            Id = monitorId,
            Kind = EntityKind.Movie,
            EntityId = entityId,
            Status = MonitorStatus.Active,
            Title = "Arrival",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var acquisitions = new RecordingAcquisitions([entityId]);
        acquisitions.ReacquireEligibilityObserved = async () => {
            var monitor = await db.Monitors.SingleAsync(row => row.Id == monitorId);
            monitor.Status = MonitorStatus.Paused;
            await db.SaveChangesAsync();
        };
        var storage = new RecordingStorage();
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, new RecordingSuppressions(), acquisitions,
            new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Null(await db.Monitors.SingleOrDefaultAsync(row => row.Id == monitorId));
        Assert.Equal(
            [(RecordingAcquisitions.AcquisitionId, AcquisitionTeardownIntent.Remove)],
            acquisitions.ClaimedTeardowns);
        Assert.Equal([RecordingAcquisitions.AcquisitionId], acquisitions.DiscardedTransferRemovals);
        Assert.Equal(["/media/movies/Arrival/Arrival.mkv"], storage.DeletedPaths);
    }

    [Fact]
    public async Task FullRemovalIgnoresAStaleReacquisitionEligibilityTransition() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var entityId = Guid.NewGuid();
        var monitorId = Guid.NewGuid();
        db.Entities.Add(NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(entityId, "/media/movies/Arrival/Arrival.mkv"));
        db.Monitors.Add(new MonitorRow {
            Id = monitorId,
            Kind = EntityKind.Movie,
            EntityId = entityId,
            Status = MonitorStatus.Active,
            Title = "Arrival",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var acquisitions = new RecordingAcquisitions([entityId]);
        var eligibilityChecks = 0;
        acquisitions.ReacquireEligibilityObserved = () => {
            eligibilityChecks++;
            if (eligibilityChecks == 2) {
                acquisitions.IneligibleReacquireIds.Add(RecordingAcquisitions.AcquisitionId);
            }
            return Task.CompletedTask;
        };
        var storage = new RecordingStorage();
        var service = new MediaEntityDeletionService(
            db,
            new FakeRoots(root),
            storage,
            new RecordingSuppressions(),
            acquisitions,
            new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(
            entityId,
            deleteFiles: true,
            CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Equal(0, eligibilityChecks);
        Assert.Equal(
            [(RecordingAcquisitions.AcquisitionId, AcquisitionTeardownIntent.Remove)],
            acquisitions.ClaimedTeardowns);
        Assert.Equal([RecordingAcquisitions.AcquisitionId], acquisitions.DiscardedTransferRemovals);
        Assert.Equal(["/media/movies/Arrival/Arrival.mkv"], storage.DeletedPaths);
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == entityId));
    }

    [Fact]
    public async Task FullDeleteCompletesAStuckUnmonitorStoppingClaim() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var entityId = Guid.NewGuid();
        var monitorId = Guid.NewGuid();
        db.Entities.Add(NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(entityId, "/media/movies/Arrival/Arrival.mkv"));
        db.Monitors.Add(new MonitorRow {
            Id = monitorId,
            Kind = EntityKind.Movie,
            EntityId = entityId,
            AcquisitionId = RecordingAcquisitions.AcquisitionId,
            Status = MonitorStatus.Stopping,
            Title = "Arrival",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var acquisitions = new RecordingAcquisitions([entityId]);
        acquisitions.TeardownClaims[RecordingAcquisitions.AcquisitionId] = AcquisitionTeardownIntent.Remove;
        var storage = new RecordingStorage();
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, new RecordingSuppressions(), acquisitions,
            new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.False(result.Reverted);
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == entityId));
        Assert.Null(await db.Monitors.SingleOrDefaultAsync(row => row.Id == monitorId));
        Assert.Equal(
            [(RecordingAcquisitions.AcquisitionId, AcquisitionTeardownIntent.Remove)],
            acquisitions.ClaimedTeardowns);
        Assert.Equal([RecordingAcquisitions.AcquisitionId], acquisitions.DiscardedTransferRemovals);
        Assert.Equal(["/media/movies/Arrival/Arrival.mkv"], storage.DeletedPaths);
    }

    [Fact]
    public async Task FilelessClaimedReacquisitionIsRemovedByAFullDeleteRetry() {
        await using var db = CreateContext();
        var entityId = Guid.NewGuid();
        var monitorId = Guid.NewGuid();
        var entity = NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival");
        entity.IsWanted = true;
        db.Entities.Add(entity);
        db.Monitors.Add(new MonitorRow {
            Id = monitorId,
            Kind = EntityKind.Movie,
            EntityId = entityId,
            AcquisitionId = RecordingAcquisitions.AcquisitionId,
            Status = MonitorStatus.DeletingFiles,
            Title = "Arrival",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var acquisitions = new RecordingAcquisitions([entityId], db);
        acquisitions.TeardownClaims[RecordingAcquisitions.AcquisitionId] = AcquisitionTeardownIntent.Reacquire;
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(), new RecordingStorage(), new RecordingSuppressions(), acquisitions,
            new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.False(result.Reverted);
        Assert.Empty(acquisitions.Reacquired);
        Assert.Equal([RecordingAcquisitions.AcquisitionId], acquisitions.Deleted);
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == entityId));
        Assert.Null(await db.Monitors.SingleOrDefaultAsync(row => row.Id == monitorId));
    }

    [Fact]
    public async Task FullRemovalDoesNotCreateAReacquisitionReplacement() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var entityId = Guid.NewGuid();
        var acquisitionId = Guid.NewGuid();
        var monitorId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(entityId, "/media/movies/Arrival/Arrival.mkv"));
        db.Acquisitions.Add(new AcquisitionRow {
            Id = acquisitionId,
            EntityId = entityId,
            Kind = EntityKind.Movie,
            Status = AcquisitionStatus.Imported,
            Title = "Arrival",
            Year = 2016,
            IdentityNamespace = "tmdb",
            IdentityValue = "329865",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.Monitors.Add(new MonitorRow {
            Id = monitorId,
            Kind = EntityKind.Movie,
            EntityId = entityId,
            AcquisitionId = acquisitionId,
            Status = MonitorStatus.Active,
            Title = "Arrival",
            CreatedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        var jobs = new MergedImportTestSupport.RecordingJobQueue();
        var monitorStore = new ThrowOnceAfterRetargetMonitorStore(new EfMonitorStore(db));
        var acquisitionService = new AcquisitionService(
            AcquisitionTestFactory.Store(db),
            new ThrowingBlocklistStore(),
            jobs,
            new MergedImportTestSupport.ThrowingClientConfigStore(),
            new MergedImportTestSupport.ThrowingClientFactory(),
            new EmptyImportedFilesReader(),
            new EfAcquisitionHistoryStore(db),
            NullLogger<AcquisitionService>.Instance,
            monitorStore,
            new AcquisitionJobCleanup(db),
            new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)),
            new AcquisitionImportResetCleanup(new TestFileMutationGuard(),
                db,
                new Prismedia.Application.Jobs.Scanning.VideoScanConcurrencyGate(),
                NullLogger<AcquisitionImportResetCleanup>.Instance));
        var service = new MediaEntityDeletionService(
            db,
            new FakeRoots(root),
            new RecordingStorage(),
            new RecordingSuppressions(),
            acquisitionService,
            jobs,
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Empty(await db.Acquisitions.AsNoTracking().ToArrayAsync());
        Assert.Empty(await db.Monitors.AsNoTracking().ToArrayAsync());
        Assert.Null(await db.Entities.AsNoTracking().SingleOrDefaultAsync(row => row.Id == entityId));
        Assert.DoesNotContain(jobs.Enqueued, job => job.Type == JobType.AcquisitionSearch);
    }

    [Fact]
    public async Task ConfirmedDeleteForcePurgesLocalStateWhenAcquisitionCompletionThrows() {
        await using var db = CreateContext();
        await AssertConfirmedDeleteForcePurgesLocalStateAsync(db);
    }

    [Fact]
    public async Task ConfirmedDeleteForcePurgesLocalStateOnPostgresWhenAcquisitionCompletionThrows() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        await AssertConfirmedDeleteForcePurgesLocalStateAsync(db);
    }

    private static async Task AssertConfirmedDeleteForcePurgesLocalStateAsync(PrismediaDbContext db) {
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/music", "Music", true, false, false, true, false, false);
        var entityId = Guid.NewGuid();
        var acquisitionId = RecordingAcquisitions.AcquisitionId;
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(NewEntity(entityId, EntityKind.Audio.ToCode(), "Frozen"));
        db.EntityFiles.Add(NewSourceFile(entityId, "/media/music/Frozen/01 Frozen Heart.flac"));
        db.Acquisitions.Add(new AcquisitionRow {
            Id = acquisitionId,
            EntityId = entityId,
            Kind = EntityKind.Audio,
            Status = AcquisitionStatus.Imported,
            Title = "Frozen",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.Monitors.Add(new MonitorRow {
            Id = Guid.NewGuid(),
            Kind = EntityKind.Audio,
            EntityId = entityId,
            AcquisitionId = acquisitionId,
            Status = MonitorStatus.Active,
            Title = "Frozen",
            CreatedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var acquisitions = new RecordingAcquisitions([entityId]);
        acquisitions.CompletionFailureIds.Add(acquisitionId);
        var service = new MediaEntityDeletionService(
            db,
            new FakeRoots(root),
            new RecordingStorage(),
            new RecordingSuppressions(),
            acquisitions,
            new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Null(await db.Entities.AsNoTracking().SingleOrDefaultAsync(row => row.Id == entityId));
        Assert.Empty(await db.Acquisitions.AsNoTracking().ToArrayAsync());
        Assert.Empty(await db.Monitors.AsNoTracking().ToArrayAsync());
    }

    [Fact]
    public async Task MultiTargetFullRemovalNeverInvokesReacquisition() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var seriesId = Guid.NewGuid();
        var firstSeasonId = Guid.NewGuid();
        var secondSeasonId = Guid.NewGuid();
        var firstMonitorId = Guid.NewGuid();
        var secondMonitorId = Guid.NewGuid();
        db.Entities.AddRange(
            NewEntity(seriesId, EntityKind.VideoSeries.ToCode(), "Crash Show"),
            NewEntity(firstSeasonId, EntityKind.VideoSeason.ToCode(), "Season 1", seriesId, 1),
            NewEntity(secondSeasonId, EntityKind.VideoSeason.ToCode(), "Season 2", seriesId, 2));
        db.EntityFiles.AddRange(
            NewSourceFile(seriesId, "/media/tv/Crash Show"),
            NewSourceFile(firstSeasonId, "/media/tv/Crash Show/Season 01"),
            NewSourceFile(secondSeasonId, "/media/tv/Crash Show/Season 02"));
        db.Monitors.AddRange(
            new MonitorRow {
                Id = firstMonitorId, Kind = EntityKind.VideoSeason, EntityId = firstSeasonId,
                AcquisitionId = RecordingAcquisitions.AcquisitionId, Status = MonitorStatus.Active,
                Title = "Season 1", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
            },
            new MonitorRow {
                Id = secondMonitorId, Kind = EntityKind.VideoSeason, EntityId = secondSeasonId,
                AcquisitionId = RecordingAcquisitions.ActiveAcquisitionId, Status = MonitorStatus.Active,
                Title = "Season 2", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
            });
        await db.SaveChangesAsync();

        var acquisitions = new RecordingAcquisitions([]);
        acquisitions.AcquisitionIdsByEntity[firstSeasonId] = [RecordingAcquisitions.AcquisitionId];
        acquisitions.AcquisitionIdsByEntity[secondSeasonId] = [RecordingAcquisitions.ActiveAcquisitionId];
        var firstReplacementId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000011");
        var secondReplacementId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000012");
        var crashSecondOnce = true;
        acquisitions.ReacquireOverride = async acquisitionId => {
            if (acquisitionId == RecordingAcquisitions.ActiveAcquisitionId && crashSecondOnce) {
                crashSecondOnce = false;
                throw new IOException("Simulated process crash after the first replacement.");
            }

            var isFirst = acquisitionId == RecordingAcquisitions.AcquisitionId;
            var monitorId = isFirst ? firstMonitorId : secondMonitorId;
            var entityId = isFirst ? firstSeasonId : secondSeasonId;
            var replacementId = isFirst ? firstReplacementId : secondReplacementId;
            var monitor = await db.Monitors.SingleAsync(row => row.Id == monitorId);
            monitor.AcquisitionId = replacementId;
            monitor.Status = MonitorStatus.Active;
            monitor.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            acquisitions.AcquisitionIdsByEntity[entityId] = [replacementId];
            acquisitions.TeardownClaims.Remove(acquisitionId);
            return replacementId;
        };
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), new RecordingStorage(), new RecordingSuppressions(), acquisitions,
            new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(seriesId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Empty(await db.Entities.ToArrayAsync());
        Assert.Empty(await db.Monitors.ToArrayAsync());
        Assert.Empty(acquisitions.Reacquired);
        Assert.Equal(
            [RecordingAcquisitions.AcquisitionId, RecordingAcquisitions.ActiveAcquisitionId],
            acquisitions.Deleted.Order().ToArray());
    }

    [Theory]
    [InlineData(ActiveMonitorTarget.EntityId)]
    [InlineData(ActiveMonitorTarget.AcquisitionEntityId)]
    public async Task ActiveMonitorEffectiveTargetsAreRemovedWithTheEntity(ActiveMonitorTarget target) {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/movies", "Movies", true, true, false, false, false, false);
        var entityId = Guid.NewGuid();
        db.Entities.Add(NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival"));
        db.EntityFiles.Add(NewSourceFile(entityId, "/media/movies/Arrival/Arrival.mkv"));

        var monitor = new MonitorRow {
            Id = Guid.NewGuid(),
            Kind = EntityKind.Movie,
            Status = MonitorStatus.Active,
            Title = "Arrival",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var acquisitions = new RecordingAcquisitions([]);
        switch (target) {
            case ActiveMonitorTarget.EntityId:
                monitor.EntityId = entityId;
                break;
            case ActiveMonitorTarget.AcquisitionEntityId:
                monitor.AcquisitionId = RecordingAcquisitions.AcquisitionId;
                db.Acquisitions.Add(new AcquisitionRow {
                    Id = RecordingAcquisitions.AcquisitionId,
                    Kind = EntityKind.Movie,
                    EntityId = entityId,
                    Status = AcquisitionStatus.Imported,
                    Title = "Arrival",
                    CreatedAt = DateTimeOffset.UtcNow,
                    UpdatedAt = DateTimeOffset.UtcNow
                });
                acquisitions = new RecordingAcquisitions([entityId], db);
                break;
        }

        db.Monitors.Add(monitor);
        await db.SaveChangesAsync();
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), new RecordingStorage(), new RecordingSuppressions(), acquisitions,
            new NullJobQueue(),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.False(result.Reverted);
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == entityId));
        Assert.Null(await db.Monitors.SingleOrDefaultAsync(row => row.Id == monitor.Id));
    }

    [Fact]
    public async Task AncestorMonitorDoesNotOverrideAnExplicitlySuppressedChild() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var (_, seasonId, episodeId) = await SeedSeriesTreeAsync(db, root.Path, MonitorStatus.Active);
        var seasonIdentity = new ExternalIdentity("tmdbseason", "8379:1");
        db.EntityExternalIds.Add(new EntityExternalIdRow {
            Id = Guid.NewGuid(),
            EntityId = seasonId,
            Provider = seasonIdentity.Namespace,
            Value = seasonIdentity.Value,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var acquisitions = new RecordingAcquisitions([seasonId]);
        var suppressions = new RecordingSuppressions([seasonIdentity]);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), new RecordingStorage(), suppressions, acquisitions,
            new NullJobQueue(),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(seasonId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.False(result.Reverted);
        Assert.Empty(await db.Entities.Where(row => row.Id == seasonId || row.Id == episodeId).ToArrayAsync());
        Assert.Equal([RecordingAcquisitions.AcquisitionId], acquisitions.Deleted);
        Assert.Empty(acquisitions.Reacquired);
        Assert.Contains(seasonIdentity, suppressions.SuppressedIdentities);
    }

    [Fact]
    public async Task MixedTreeFullRemovalDeletesEveryMonitoredAndUnmonitoredBranch() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var tree = await SeedMixedSeriesTreeAsync(db, root.Path);
        var storage = new RecordingStorage();
        var suppressions = new RecordingSuppressions();
        var acquisitions = new RecordingAcquisitions([]);
        acquisitions.AcquisitionIdsByEntity[tree.MonitoredSeasonId] = [
            RecordingAcquisitions.AcquisitionId,
            RecordingAcquisitions.OlderAcquisitionId
        ];
        acquisitions.AcquisitionIdsByEntity[tree.UnmonitoredSeasonId] = [RecordingAcquisitions.ActiveAcquisitionId];
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, suppressions, acquisitions,
            new NullJobQueue(),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(tree.SeriesId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.False(result.Reverted);
        Assert.Equal([$"{root.Path}/Mixed Show"], storage.DeletedPaths);
        Assert.Empty(await db.Entities.ToArrayAsync());
        Assert.Empty(acquisitions.Reacquired);
        Assert.Equal(
            [RecordingAcquisitions.AcquisitionId, RecordingAcquisitions.OlderAcquisitionId, RecordingAcquisitions.ActiveAcquisitionId],
            acquisitions.Deleted.Order().ToArray());
        Assert.Contains(tree.SeriesIdentity, suppressions.SuppressedIdentities);
        Assert.DoesNotContain(tree.UnmonitoredSeasonIdentity, suppressions.SuppressedIdentities);
        Assert.DoesNotContain(tree.MonitoredSeasonIdentity, suppressions.SuppressedIdentities);
        Assert.Empty(await db.Monitors.ToArrayAsync());
    }

    [Fact]
    public async Task MixedTreeFullRemovalOverridesStaleAcquisitionEligibility() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var tree = await SeedMixedSeriesTreeAsync(db, root.Path);
        var entityIds = await db.Entities.Select(row => row.Id).OrderBy(value => value).ToArrayAsync();
        var sourceFileIds = await db.EntityFiles
            .Where(file => file.Role == EntityFileRole.Source)
            .Select(file => file.Id)
            .OrderBy(value => value)
            .ToArrayAsync();
        var monitorIds = await db.Monitors.Select(row => row.Id).OrderBy(value => value).ToArrayAsync();
        var storage = new RecordingStorage();
        var suppressions = new RecordingSuppressions();
        var acquisitions = new RecordingAcquisitions([]);
        acquisitions.AcquisitionIdsByEntity[tree.MonitoredSeasonId] = [
            RecordingAcquisitions.AcquisitionId,
            RecordingAcquisitions.OlderAcquisitionId
        ];
        acquisitions.AcquisitionIdsByEntity[tree.UnmonitoredSeasonId] = [RecordingAcquisitions.ActiveAcquisitionId];
        acquisitions.IneligibleRemovalIds.Add(RecordingAcquisitions.ActiveAcquisitionId);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, suppressions, acquisitions,
            new NullJobQueue(),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(tree.SeriesId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Equal([$"{root.Path}/Mixed Show"], storage.DeletedPaths);
        Assert.Empty(await db.Entities.ToArrayAsync());
        Assert.Empty(await db.EntityFiles.ToArrayAsync());
        Assert.Empty(await db.Monitors.ToArrayAsync());
        Assert.Equal(
            [RecordingAcquisitions.AcquisitionId, RecordingAcquisitions.OlderAcquisitionId, RecordingAcquisitions.ActiveAcquisitionId],
            acquisitions.Deleted.Order().ToArray());
        Assert.Empty(acquisitions.Reacquired);
        Assert.Contains(tree.SeriesIdentity, suppressions.SuppressedIdentities);
    }

    [Fact]
    public async Task PhysicalDeletionFailureKeepsTheCompleteDatabaseAndLifecycleState() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var (seriesId, seasonId, episodeId) = await SeedSeriesTreeAsync(db, root.Path, MonitorStatus.Paused);
        var entityIds = await db.Entities.Select(row => row.Id).OrderBy(value => value).ToArrayAsync();
        var sourceFileIds = await db.EntityFiles
            .Where(file => file.Role == EntityFileRole.Source)
            .Select(file => file.Id)
            .OrderBy(value => value)
            .ToArrayAsync();
        var monitorIds = await db.Monitors.Select(row => row.Id).ToArrayAsync();
        var failedPath = $"{root.Path}/Clifford the Big Red Dog";
        var storage = new RecordingStorage();
        storage.FailPaths.Add(failedPath);
        var acquisitions = new RecordingAcquisitions([seasonId]);
        var suppressions = new RecordingSuppressions();
        var jobs = new NullJobQueue(hasPending: false);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, suppressions, acquisitions,
            jobs,
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(seriesId, deleteFiles: true, CancellationToken.None);

        Assert.False(result.Deleted);
        Assert.Equal(MediaEntityDeleteFailureKind.Conflict, result.FailureKind);
        Assert.Contains(failedPath, result.Message, StringComparison.Ordinal);
        Assert.Equal([failedPath], storage.AttemptedPaths);
        Assert.Empty(storage.DeletedPaths);
        Assert.Equal(entityIds, await db.Entities.Select(row => row.Id).OrderBy(value => value).ToArrayAsync());
        Assert.Equal(sourceFileIds, await db.EntityFiles
            .Where(file => file.Role == EntityFileRole.Source)
            .Select(file => file.Id)
            .OrderBy(value => value)
            .ToArrayAsync());
        Assert.Equal(monitorIds, await db.Monitors.Select(row => row.Id).ToArrayAsync());
        Assert.Empty(acquisitions.Deleted);
        Assert.Empty(acquisitions.Reacquired);
        Assert.Empty(suppressions.SuppressedIdentities);
        Assert.Empty(jobs.Enqueued);
        Assert.NotNull(await db.Entities.SingleOrDefaultAsync(row => row.Id == episodeId));
        var rootClaim = await db.Entities.SingleAsync(row => row.Id == seriesId);
        Assert.Equal(EntityLifecycleClaimKind.DeletingFiles, rootClaim.LifecycleClaimKind);
        Assert.NotNull(rootClaim.LifecycleClaimId);
    }

    [Fact]
    public async Task PartialPhysicalDeletionFailureKeepsDatabaseRowsWithoutReconciliationWork() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/images", "Images", true, false, true, false, false, false);
        var galleryId = Guid.NewGuid();
        var firstImageId = Guid.NewGuid();
        var secondImageId = Guid.NewGuid();
        var firstPath = $"{root.Path}/one.jpg";
        var secondPath = $"{root.Path}/two.jpg";
        db.Entities.AddRange(
            NewEntity(galleryId, EntityKind.Gallery.ToCode(), "Mixed Gallery"),
            NewEntity(firstImageId, EntityKind.Image.ToCode(), "One", galleryId, 1),
            NewEntity(secondImageId, EntityKind.Image.ToCode(), "Two", galleryId, 2));
        db.EntityFiles.AddRange(
            NewSourceFile(firstImageId, firstPath),
            NewSourceFile(secondImageId, secondPath));
        await db.SaveChangesAsync();
        var sourceFileIds = await db.EntityFiles.Select(file => file.Id).OrderBy(value => value).ToArrayAsync();
        var storage = new RecordingStorage();
        storage.FailPaths.Add(secondPath);
        var jobs = new NullJobQueue(hasPending: false);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), storage, new RecordingSuppressions(),
            new RecordingAcquisitions([]), jobs,
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(galleryId, deleteFiles: true, CancellationToken.None);

        Assert.False(result.Deleted);
        Assert.Equal(MediaEntityDeleteFailureKind.Conflict, result.FailureKind);
        Assert.Contains(secondPath, result.Message, StringComparison.Ordinal);
        Assert.Equal([firstPath, secondPath], storage.AttemptedPaths);
        Assert.Equal([firstPath], storage.DeletedPaths);
        Assert.Equal(3, await db.Entities.CountAsync());
        Assert.Equal(sourceFileIds, await db.EntityFiles.Select(file => file.Id).OrderBy(value => value).ToArrayAsync());
        Assert.Empty(jobs.Enqueued);
    }

    [Fact]
    public async Task DirectParentMonitorIsRemovedWithItsFullTree() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var (seriesId, seasonId, episodeId) = await SeedSeriesTreeAsync(db, root.Path, MonitorStatus.Active);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), new RecordingStorage(), new RecordingSuppressions(),
            new RecordingAcquisitions([]), new NullJobQueue(),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(seriesId, deleteFiles: true, CancellationToken.None);

        Assert.False(result.Reverted);
        Assert.Empty(await db.Entities.Where(row => row.Id == seriesId || row.Id == seasonId || row.Id == episodeId).ToArrayAsync());
    }

    [Fact]
    public async Task DirectParentMonitorDoesNotRetainAnyChildBranch() {
        await using var db = CreateContext();
        var root = new FileLibraryRoot(Guid.NewGuid(), "/media/tv", "TV", true, true, false, false, false, false);
        var (seriesId, seasonId, episodeId) = await SeedSeriesTreeAsync(db, root.Path, MonitorStatus.Active);
        var seasonIdentity = new ExternalIdentity("tmdbseason", "8379:1");
        db.EntityExternalIds.Add(NewExternalId(seasonId, seasonIdentity));
        await db.SaveChangesAsync();
        var suppressions = new RecordingSuppressions([seasonIdentity]);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(root), new RecordingStorage(), suppressions,
            new RecordingAcquisitions([]), new NullJobQueue(),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(seriesId, deleteFiles: true, CancellationToken.None);

        Assert.False(result.Reverted);
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == seriesId));
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == seasonId));
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == episodeId));
        Assert.DoesNotContain($"{seasonIdentity.Namespace}:{seasonIdentity.Value}", suppressions.Suppressed);
    }

    [Fact]
    public async Task RefusesUnknownAndNonMediaKinds() {
        await using var db = CreateContext();
        var tagId = Guid.NewGuid();
        db.Entities.Add(NewEntity(tagId, EntityKind.Tag.ToCode(), "Some Tag"));
        await db.SaveChangesAsync();

        var service = new MediaEntityDeletionService(
            db, new FakeRoots(), new RecordingStorage(), new RecordingSuppressions(),
            new RecordingAcquisitions([]), new NullJobQueue(),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var missing = await service.DeleteAsync(Guid.NewGuid(), true, CancellationToken.None);
        Assert.False(missing.Deleted);
        Assert.Equal(MediaEntityDeleteFailureKind.NotFound, missing.FailureKind);
        var tag = await service.DeleteAsync(tagId, true, CancellationToken.None);
        Assert.False(tag.Deleted);
        Assert.Equal(MediaEntityDeleteFailureKind.NotDeletable, tag.FailureKind);
        Assert.NotNull(await db.Entities.FirstOrDefaultAsync(row => row.Id == tagId));
    }

    [Fact]
    public async Task DeleteFilesFullyRemovesAFilelessWantedEntityAndItsLifecycleState() {
        await using var db = CreateContext();
        var entityId = Guid.NewGuid();
        var monitorId = Guid.NewGuid();
        var entity = NewEntity(entityId, EntityKind.Movie.ToCode(), "Arrival");
        entity.IsWanted = true;
        db.Entities.Add(entity);
        db.Monitors.Add(new MonitorRow {
            Id = monitorId,
            Kind = EntityKind.Movie,
            EntityId = entityId,
            Status = MonitorStatus.Active,
            Title = "Arrival",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var storage = new RecordingStorage();
        var acquisitions = new RecordingAcquisitions([entityId]);
        var service = new MediaEntityDeletionService(
            db, new FakeRoots(), storage, new RecordingSuppressions(), acquisitions,
            new NullJobQueue(hasPending: false),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance);

        var result = await service.DeleteAsync(entityId, deleteFiles: true, CancellationToken.None);

        Assert.True(result.Deleted);
        Assert.Null(await db.Entities.SingleOrDefaultAsync(row => row.Id == entityId));
        Assert.Null(await db.Monitors.SingleOrDefaultAsync(row => row.Id == monitorId));
        Assert.Empty(storage.AttemptedPaths);
        Assert.Equal([RecordingAcquisitions.AcquisitionId], acquisitions.DiscardedTransferRemovals);
        Assert.Equal([RecordingAcquisitions.AcquisitionId], acquisitions.Deleted);
        Assert.Empty(acquisitions.Reacquired);
    }

    /// <summary>A series → season → episode tree with source paths under <paramref name="basePath"/>, a container monitor, and a tmdb identity.</summary>
    private static async Task<(Guid SeriesId, Guid SeasonId, Guid EpisodeId)> SeedSeriesTreeAsync(
        PrismediaDbContext db, string basePath, MonitorStatus monitorStatus = MonitorStatus.Paused) {
        var seriesId = Guid.NewGuid();
        var seasonId = Guid.NewGuid();
        var episodeId = Guid.NewGuid();
        db.Entities.AddRange(
            NewEntity(seriesId, EntityKind.VideoSeries.ToCode(), "Clifford the Big Red Dog"),
            NewEntity(seasonId, EntityKind.VideoSeason.ToCode(), "Season 1", seriesId),
            NewEntity(episodeId, EntityKind.VideoEpisode.ToCode(), "Little Clifford", seasonId));
        db.EntityFiles.AddRange(
            NewSourceFile(seriesId, $"{basePath}/Clifford the Big Red Dog"),
            NewSourceFile(seasonId, $"{basePath}/Clifford the Big Red Dog/Season 01"),
            NewSourceFile(episodeId, $"{basePath}/Clifford the Big Red Dog/Season 01/Clifford S01E01.mkv"));
        db.EntityExternalIds.Add(new EntityExternalIdRow {
            Id = Guid.NewGuid(), EntityId = seriesId, Provider = " TMDB ", Value = " 8379 ",
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        });
        db.Monitors.Add(new MonitorRow {
            Id = Guid.NewGuid(), Kind = EntityKind.VideoSeries, EntityId = seriesId, Status = monitorStatus,
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        return (seriesId, seasonId, episodeId);
    }

    private static async Task<MixedSeriesTree> SeedMixedSeriesTreeAsync(
        PrismediaDbContext db,
        string basePath) {
        var seriesId = Guid.NewGuid();
        var monitoredSeasonId = Guid.NewGuid();
        var monitoredEpisodeId = Guid.NewGuid();
        var unmonitoredSeasonId = Guid.NewGuid();
        var unmonitoredEpisodeId = Guid.NewGuid();
        db.Entities.AddRange(
            NewEntity(seriesId, EntityKind.VideoSeries.ToCode(), "Mixed Show", sortOrder: 0),
            NewEntity(monitoredSeasonId, EntityKind.VideoSeason.ToCode(), "Season 1", seriesId, 1),
            NewEntity(monitoredEpisodeId, EntityKind.VideoEpisode.ToCode(), "Episode 1", monitoredSeasonId, 1),
            NewEntity(unmonitoredSeasonId, EntityKind.VideoSeason.ToCode(), "Season 2", seriesId, 2),
            NewEntity(unmonitoredEpisodeId, EntityKind.VideoEpisode.ToCode(), "Episode 2", unmonitoredSeasonId, 1));
        db.EntityFiles.AddRange(
            NewSourceFile(seriesId, $"{basePath}/Mixed Show"),
            NewSourceFile(monitoredSeasonId, $"{basePath}/Mixed Show/Season 01"),
            NewSourceFile(monitoredEpisodeId, $"{basePath}/Mixed Show/Season 01/Mixed Show S01E01.mkv"),
            NewSourceFile(unmonitoredSeasonId, $"{basePath}/Mixed Show/Season 02"),
            NewSourceFile(unmonitoredEpisodeId, $"{basePath}/Mixed Show/Season 02/Mixed Show S02E01.mkv"));
        var seriesIdentity = new ExternalIdentity("tmdb", "101");
        var monitoredSeasonIdentity = new ExternalIdentity("tmdbseason", "101:1");
        var unmonitoredSeasonIdentity = new ExternalIdentity("tmdbseason", "101:2");
        db.EntityExternalIds.AddRange(
            NewExternalId(seriesId, seriesIdentity),
            NewExternalId(monitoredSeasonId, monitoredSeasonIdentity),
            NewExternalId(unmonitoredSeasonId, unmonitoredSeasonIdentity));
        db.Monitors.AddRange(
            new MonitorRow {
                Id = Guid.NewGuid(), Kind = EntityKind.VideoSeries, EntityId = seriesId,
                Status = MonitorStatus.Active, Title = "Mixed Show",
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
            },
            new MonitorRow {
                Id = Guid.NewGuid(), Kind = EntityKind.VideoSeason, EntityId = monitoredSeasonId,
                AcquisitionId = RecordingAcquisitions.OlderAcquisitionId,
                Status = MonitorStatus.Active, Title = "Season 1",
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
            },
            new MonitorRow {
                Id = Guid.NewGuid(), Kind = EntityKind.VideoSeason, EntityId = unmonitoredSeasonId,
                Status = MonitorStatus.Paused, Title = "Season 2",
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
            });
        await db.SaveChangesAsync();
        return new MixedSeriesTree(
            seriesId,
            monitoredSeasonId,
            monitoredEpisodeId,
            unmonitoredSeasonId,
            unmonitoredEpisodeId,
            seriesIdentity,
            monitoredSeasonIdentity,
            unmonitoredSeasonIdentity);
    }

    private static EntityRow NewEntity(
        Guid id,
        string kind,
        string title,
        Guid? parentId = null,
        int? sortOrder = null) => new() {
        Id = id, KindCode = kind, Title = title, ParentEntityId = parentId, SortOrder = sortOrder,
        CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
    };

    private static EntityExternalIdRow NewExternalId(Guid entityId, ExternalIdentity identity) => new() {
        Id = Guid.NewGuid(), EntityId = entityId, Provider = identity.Namespace, Value = identity.Value,
        CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
    };

    private static EntityFileRow NewSourceFile(Guid entityId, string path) => new() {
        Id = Guid.NewGuid(), EntityId = entityId, Role = EntityFileRole.Source, Path = path,
        CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
    };

    private static EntitySourceRow NewFolderSource(Guid entityId, string path) => new() {
        EntityId = entityId,
        Code = EntitySourceCode.Folder.ToCode(),
        Value = path,
        UpdatedAt = DateTimeOffset.UtcNow
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletingTheLastFileSettlesTheEmptyRootOnlyWhenTheFileWasStillThere(bool alreadyGone) {
        await using var db = CreateContext();
        var folder = Directory.CreateTempSubdirectory("prismedia-last-file-");
        try {
            var root = new FileLibraryRoot(Guid.NewGuid(), folder.FullName, "Movies", true, true, true, false, false, false);
            var movieId = Guid.NewGuid();
            var moviePath = Path.Combine(root.Path, "film.mkv");
            db.Entities.Add(NewEntity(movieId, EntityKind.Movie.ToCode(), "Film"));
            db.EntityFiles.Add(NewSourceFile(movieId, moviePath));
            await db.SaveChangesAsync();
            var snapshots = new EfScanSnapshotStore(db);
            var scanKind = JobType.ScanLibrary.ToCode();
            await snapshots.ApplyAsync(root.Id, scanKind,
                new ScanDelta([new FileSignature(moviePath, 1, 1)], [], [], 0), CancellationToken.None);
            var storage = new RecordingStorage();
            if (alreadyGone) storage.NotFoundPaths.Add(moviePath);

            var result = await CreateDeletionService(db, root, storage, snapshots: snapshots)
                .DeleteAsync(movieId, deleteFiles: true, CancellationToken.None);

            Assert.True(result.Deleted);
            Assert.Equal(alreadyGone ? 1 : 0, (await snapshots.LoadAsync(root.Id, scanKind, CancellationToken.None)).Count);
        } finally {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedPhysicalDeletionApprovesOnlySuccessfulPathsEvenWhenTheRootLooksEmpty(bool failure) {
        await using var db = CreateContext();
        var folder = Directory.CreateTempSubdirectory("prismedia-mixed-deletion-");
        try {
            var root = new FileLibraryRoot(Guid.NewGuid(), folder.FullName, "Movies", true, true, false, false, false, false);
            var movieId = Guid.NewGuid();
            var first = Path.Combine(root.Path, "first.mkv");
            var second = Path.Combine(root.Path, "second.mkv");
            db.Entities.Add(NewEntity(movieId, EntityKind.Movie.ToCode(), "Film"));
            db.EntityFiles.AddRange(NewSourceFile(movieId, first), NewSourceFile(movieId, second));
            await db.SaveChangesAsync();
            var snapshots = new EfScanSnapshotStore(db);
            var scanKind = JobType.ScanLibrary.ToCode();
            await snapshots.ApplyAsync(root.Id, scanKind,
                new ScanDelta([new(first, 1, 1), new(second, 1, 1)], [], [], 0), default);
            var storage = new RecordingStorage();
            if (failure) storage.FailPaths.Add(second);
            else storage.NotFoundPaths.Add(second);
            var result = await CreateDeletionService(db, root, storage, snapshots: snapshots)
                .DeleteAsync(movieId, deleteFiles: true, default);
            Assert.Equal(!failure, result.Deleted);
            var entries = await snapshots.LoadAsync(root.Id, scanKind, default);
            Assert.Equal(first, Assert.Single(entries, file => file.RemovalApproved).Path);
            Assert.Equal(second, Assert.Single(entries, file => !file.RemovalApproved).Path);
        } finally {
            folder.Delete(recursive: true);
        }
    }

    private static MediaEntityDeletionService CreateDeletionService(
        PrismediaDbContext db,
        FileLibraryRoot root,
        RecordingStorage storage,
        ManagedGeneratedSourceRoot? generatedSources = null,
        EfScanSnapshotStore? snapshots = null) =>
        new(
            db,
            new FakeRoots(root),
            storage,
            new RecordingSuppressions(),
            new RecordingAcquisitions([]),
            new NullJobQueue(),
            new Prismedia.Infrastructure.Media.Processing.AssetPathService(System.IO.Path.GetTempPath()),
            new EfEntityHierarchyReader(db),
            NullLogger<MediaEntityDeletionService>.Instance,
            generatedSourceRoot: generatedSources,
            scanSnapshots: snapshots);

    private static PrismediaDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PrismediaDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class FakeRoots(params FileLibraryRoot[] roots) : IFilesPersistence {
        public Task<IReadOnlyList<FileLibraryRoot>> ListRootsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FileLibraryRoot>>(roots);
        public Task<FileLibraryRoot?> GetRootAsync(Guid rootId, CancellationToken cancellationToken) =>
            Task.FromResult(roots.FirstOrDefault(root => root.Id == rootId));
        public Task<IReadOnlyList<FileLinkedEntity>> ListLinkedEntitiesAsync(string absolutePath, bool hideNsfw, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FileLinkedEntity>>([]);
        public Task<IReadOnlySet<string>> ListHiddenPathsAsync(string scopeDirectory, IReadOnlyList<string> absolutePaths, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());
        public Task<IReadOnlySet<string>> ListExcludedRelativePathsAsync(Guid rootId, IReadOnlyList<string> relativePaths, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());
        public Task UpsertExclusionAsync(Guid rootId, string relativePath, FileEntryKind kind, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task RemoveExclusionAsync(Guid rootId, string relativePath, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ApplyPathPrefixRewriteAsync(string sourcePath, string targetPath, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class RecordingStorage : IManagedFileStorage {
        public List<string> AttemptedPaths { get; } = [];
        public List<string> DeletedPaths { get; } = [];
        public HashSet<string> FailPaths { get; } = [];
        public HashSet<string> NotFoundPaths { get; } = [];
        public Task DeleteAsync(ResolvedFilePath path, CancellationToken cancellationToken) {
            AttemptedPaths.Add(path.AbsolutePath);
            if (NotFoundPaths.Contains(path.AbsolutePath)) {
                throw new FileOperationException(ApiProblemCodes.NotFound, "Path was not found.");
            }
            if (FailPaths.Contains(path.AbsolutePath)) {
                throw new IOException($"Simulated storage failure for '{path.AbsolutePath}'.");
            }
            DeletedPaths.Add(path.AbsolutePath);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<FileEntry>> ListChildrenAsync(ResolvedFilePath directory, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FileDetail> GetDetailAsync(ResolvedFilePath path, IReadOnlyList<FileLinkedEntity> linkedEntities, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FileContentInfo> GetContentInfoAsync(ResolvedFilePath path, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task CreateDirectoryAsync(ResolvedFilePath path, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task WriteFileAsync(ResolvedFilePath path, Stream content, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task MoveAsync(ResolvedFilePath source, ResolvedFilePath target, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class RecordingSuppressions(params ExternalIdentity[] initiallySuppressed) : IWantedSuppressionStore {
        public List<string> Suppressed { get; } = [];
        public HashSet<ExternalIdentity> SuppressedIdentities { get; } = initiallySuppressed.ToHashSet();
        public Task SuppressAsync(IReadOnlyList<ExternalIdentity> identities, EntityKind kind, string title, CancellationToken cancellationToken) {
            Suppressed.AddRange(identities.Select(identity => $"{identity.Namespace}:{identity.Value}"));
            SuppressedIdentities.UnionWith(identities);
            return Task.CompletedTask;
        }

        public Task<IReadOnlySet<ExternalIdentity>> FilterSuppressedAsync(
            IReadOnlyList<ExternalIdentity> identities,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<ExternalIdentity>>(identities.Where(SuppressedIdentities.Contains).ToHashSet());
        public Task ClearAsync(IReadOnlyList<ExternalIdentity> identities, CancellationToken cancellationToken) {
            SuppressedIdentities.ExceptWith(identities);
            return Task.CompletedTask;
        }
    }

    public enum ActiveMonitorTarget {
        EntityId,
        AcquisitionEntityId
    }

    private sealed record MixedSeriesTree(
        Guid SeriesId,
        Guid MonitoredSeasonId,
        Guid MonitoredEpisodeId,
        Guid UnmonitoredSeasonId,
        Guid UnmonitoredEpisodeId,
        ExternalIdentity SeriesIdentity,
        ExternalIdentity MonitoredSeasonIdentity,
        ExternalIdentity UnmonitoredSeasonIdentity);

    private sealed class RecordingAcquisitions(
        IReadOnlyList<Guid> entityIdsWithAcquisition,
        PrismediaDbContext? db = null) : IAcquisitionRequestService {
        public static readonly Guid AcquisitionId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
        public static readonly Guid OlderAcquisitionId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
        public static readonly Guid ActiveAcquisitionId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000003");
        public Dictionary<Guid, IReadOnlyList<Guid>> AcquisitionIdsByEntity { get; } =
            entityIdsWithAcquisition.ToDictionary(
                entityId => entityId,
                _ => (IReadOnlyList<Guid>)[AcquisitionId]);
        public List<Guid> Deleted { get; } = [];
        public List<Guid> Reacquired { get; } = [];
        public List<Guid> ConfirmedTransferRemovals { get; } = [];
        public List<Guid> DiscardedTransferRemovals { get; } = [];
        public List<(Guid Id, AcquisitionTeardownIntent Intent)> ClaimedTeardowns { get; } = [];
        public List<(Guid Id, AcquisitionTeardownIntent Intent)> CompletedTeardowns { get; } = [];
        public Dictionary<Guid, AcquisitionTeardownIntent> TeardownClaims { get; } = [];
        public HashSet<Guid> IneligibleReacquireIds { get; } = [];
        public HashSet<Guid> IneligibleRemovalIds { get; } = [];
        public HashSet<Guid> TransferRemovalFailureIds { get; } = [];
        public HashSet<Guid> CompletionFailureIds { get; } = [];
        public Func<Task>? ReacquireEligibilityObserved { get; set; }
        public Func<Guid, Task<Guid?>>? ReacquireOverride { get; set; }
        public List<Guid> ReacquireEligibilityIds { get; } = [];
        public bool ReacquireSawWantedFileless { get; private set; }
        public Task<IReadOnlyList<Guid>> ListIdsForEntityAsync(Guid entityId, CancellationToken cancellationToken) =>
            Task.FromResult(AcquisitionIdsByEntity.GetValueOrDefault(entityId) ?? []);

        public async Task<AcquisitionReacquireEligibility> GetReacquireEligibilityAsync(
            Guid id,
            CancellationToken cancellationToken) {
            ReacquireEligibilityIds.Add(id);
            if (ReacquireEligibilityObserved is not null) {
                await ReacquireEligibilityObserved();
            }
            return IneligibleReacquireIds.Contains(id)
                ? new AcquisitionReacquireEligibility(
                    false,
                    "This acquisition cannot be changed while it is downloading.")
                : new AcquisitionReacquireEligibility(true);
        }

        public Task<AcquisitionRemovalEligibility> GetRemovalEligibilityAsync(
            Guid id,
            CancellationToken cancellationToken) =>
            Task.FromResult(IneligibleRemovalIds.Contains(id)
                ? new AcquisitionRemovalEligibility(false, "This acquisition cannot be removed safely right now.")
                : new AcquisitionRemovalEligibility(true));

        public Task ConfirmTransferRemovedAsync(Guid id, CancellationToken cancellationToken) {
            ConfirmedTransferRemovals.Add(id);
            return TransferRemovalFailureIds.Contains(id)
                ? Task.FromException(new AcquisitionConfigurationException(
                    ApiProblemCodes.AcquisitionInvalid,
                    "The recorded download client is unavailable."))
                : Task.CompletedTask;
        }

        public Task DiscardTransferForEntityDeletionAsync(Guid id, CancellationToken cancellationToken) {
            DiscardedTransferRemovals.Add(id);
            return Task.CompletedTask;
        }

        public Task<bool> ClaimTeardownAsync(
            Guid id,
            AcquisitionTeardownIntent intent,
            CancellationToken cancellationToken) {
            if (TeardownClaims.TryGetValue(id, out var existing) && existing != intent) {
                throw new AcquisitionConfigurationException(
                    ApiProblemCodes.AcquisitionInvalid,
                    "The acquisition already has a different cleanup claim.");
            }
            TeardownClaims[id] = intent;
            ClaimedTeardowns.Add((id, intent));
            return Task.FromResult(true);
        }

        public Task<bool> ClaimEntityRemovalTeardownAsync(
            Guid id,
            CancellationToken cancellationToken) {
            TeardownClaims[id] = AcquisitionTeardownIntent.Remove;
            ClaimedTeardowns.Add((id, AcquisitionTeardownIntent.Remove));
            return Task.FromResult(true);
        }

        public Task<bool> CompleteTeardownAsync(
            Guid id,
            AcquisitionTeardownIntent intent,
            CancellationToken cancellationToken) {
            Assert.Equal(intent, TeardownClaims[id]);
            CompletedTeardowns.Add((id, intent));
            if (CompletionFailureIds.Contains(id)) {
                throw new InvalidOperationException("Simulated acquisition teardown failure.");
            }
            Deleted.Add(id);
            TeardownClaims.Remove(id);
            return Task.FromResult(true);
        }

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken, bool preserveWantedLoop = false) {
            Deleted.Add(id);
            return Task.FromResult(true);
        }

        public Task<bool> DeleteForUnmonitorAsync(Guid id, CancellationToken cancellationToken) =>
            DeleteAsync(id, cancellationToken);

        public async Task<Guid?> ReacquireAsync(Guid id, CancellationToken cancellationToken) {
            if (IneligibleReacquireIds.Contains(id)) {
                throw new InvalidOperationException("This acquisition cannot be changed while it is downloading.");
            }

            if (ReacquireOverride is not null) {
                var replacement = await ReacquireOverride(id);
                Reacquired.Add(id);
                return replacement;
            }

            Reacquired.Add(id);
            if (db is not null) {
                var entityId = entityIdsWithAcquisition.Single();
                ReacquireSawWantedFileless = await db.Entities.AsNoTracking()
                    .AnyAsync(entity => entity.Id == entityId && entity.IsWanted, cancellationToken)
                    && !await db.EntityFiles.AsNoTracking()
                        .AnyAsync(file => file.EntityId == entityId && file.Role == EntityFileRole.Source, cancellationToken);
            }

            return Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
        }

        public Task<AcquisitionSummary> CreateAndSearchAsync(AcquisitionCreateRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> AnyOpenForEntityAsync(Guid entityId, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed class ThrowOnceAfterRetargetMonitorStore(IMonitorStore inner) : IMonitorStore {
        private bool _throwAfterRetarget = true;

        public Task<MonitorView> StartAsync(Guid acquisitionId, EntityKind kind, string title, string? author, CancellationToken cancellationToken) =>
            inner.StartAsync(acquisitionId, kind, title, author, cancellationToken);

        public Task<MonitorView> StartForEntityAsync(Guid entityId, EntityKind kind, string title, AcquisitionTargeting? targeting, MonitorPreset? preset, CancellationToken cancellationToken) =>
            inner.StartForEntityAsync(entityId, kind, title, targeting, preset, cancellationToken);

        public Task<MonitorView?> GetByEntityAsync(Guid entityId, CancellationToken cancellationToken) =>
            inner.GetByEntityAsync(entityId, cancellationToken);

        public Task<AcquisitionTargeting?> GetTargetingByEntityAsync(Guid entityId, CancellationToken cancellationToken) =>
            inner.GetTargetingByEntityAsync(entityId, cancellationToken);

        public Task<MonitorPreset?> GetPresetByEntityAsync(Guid entityId, CancellationToken cancellationToken) =>
            inner.GetPresetByEntityAsync(entityId, cancellationToken);

        public Task<bool> DeleteAsync(Guid monitorId, CancellationToken cancellationToken) =>
            inner.DeleteAsync(monitorId, cancellationToken);

        public Task<bool> RetargetAsync(Guid fromAcquisitionId, Guid toAcquisitionId, CancellationToken cancellationToken) =>
            inner.RetargetAsync(fromAcquisitionId, toAcquisitionId, cancellationToken);

        public async Task<bool> RetargetAfterFileDeletionAsync(
            Guid fromAcquisitionId,
            Guid toAcquisitionId,
            CancellationToken cancellationToken) {
            var retargeted = await inner.RetargetAfterFileDeletionAsync(
                fromAcquisitionId,
                toAcquisitionId,
                cancellationToken);
            if (_throwAfterRetarget) {
                _throwAfterRetarget = false;
                throw new IOException("Simulated process crash after the monitor retarget committed.");
            }

            return retargeted;
        }

        public Task<bool> SetStatusAsync(Guid monitorId, MonitorStatus status, CancellationToken cancellationToken) =>
            inner.SetStatusAsync(monitorId, status, cancellationToken);

        public Task<IReadOnlyList<MonitorView>> ListAsync(CancellationToken cancellationToken) =>
            inner.ListAsync(cancellationToken);

        public Task<WantedPage> ListMissingAsync(int page, int pageSize, EntityKind? kind, CancellationToken cancellationToken) =>
            inner.ListMissingAsync(page, pageSize, kind, cancellationToken);

        public Task<WantedPage> ListCutoffUnmetAsync(int page, int pageSize, EntityKind? kind, CancellationToken cancellationToken) =>
            inner.ListCutoffUnmetAsync(page, pageSize, kind, cancellationToken);

        public Task<MonitorView?> GetByAcquisitionAsync(Guid acquisitionId, CancellationToken cancellationToken) =>
            inner.GetByAcquisitionAsync(acquisitionId, cancellationToken);

        public Task<bool> HasActiveMonitorsAsync(CancellationToken cancellationToken) =>
            inner.HasActiveMonitorsAsync(cancellationToken);

        public Task<IReadOnlyList<DueMonitor>> ListDueMonitorsAsync(int defaultIntervalMinutes, CancellationToken cancellationToken) =>
            inner.ListDueMonitorsAsync(defaultIntervalMinutes, cancellationToken);

        public Task MarkSearchedAsync(Guid monitorId, CancellationToken cancellationToken) =>
            inner.MarkSearchedAsync(monitorId, cancellationToken);

        public Task<Guid?> CreateUpgradeChildAsync(Guid monitorId, CancellationToken cancellationToken) =>
            inner.CreateUpgradeChildAsync(monitorId, cancellationToken);

        public Task ResolveUpgradeChildAsync(Guid childId, bool succeeded, CancellationToken cancellationToken) =>
            inner.ResolveUpgradeChildAsync(childId, succeeded, cancellationToken);
    }

    private sealed class ThrowingBlocklistStore : IAcquisitionBlocklistStore {
        public Task<IReadOnlySet<string>> GetIdentitiesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task AddAsync(BlocklistAddRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<AcquisitionBlocklistEntry>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class EmptyImportedFilesReader : IImportedFilesReader {
        public IReadOnlyList<DownloadItemFile> List(string path) => [];
    }

    private sealed class NullJobQueue(bool hasPending = true, bool throwOnEnqueue = false) : IJobQueueService {
        public List<EnqueueJobRequest> Enqueued { get; } = [];
        public Task<IReadOnlyList<JobRunSnapshot>> ListAsync(bool hideNsfw, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<JobRunSnapshot>>([]);
        public Task<JobRunSnapshot> EnqueueAsync(JobType type, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<JobRunSnapshot> EnqueueAsync(EnqueueJobRequest request, CancellationToken cancellationToken) {
            if (throwOnEnqueue) {
                throw new InvalidOperationException("Simulated scan enqueue failure after deletion commit.");
            }
            Enqueued.Add(request);
            return Task.FromResult(new JobRunSnapshot(
                Guid.NewGuid(), request.Type, JobRunStatus.Queued, 0, null,
                request.PayloadJson ?? "{}", null, request.TargetEntityId, request.TargetLabel,
                DateTimeOffset.UtcNow, null, null));
        }
        public Task<bool> HasPendingAsync(JobType type, string? targetEntityId, CancellationToken cancellationToken) => Task.FromResult(hasPending);
        public Task<int> EnqueueBatchAsync(IReadOnlyList<EnqueueJobRequest> requests, CancellationToken cancellationToken) => Task.FromResult(0);
        public Task<int> CancelAsync(JobType? type, CancellationToken cancellationToken) => Task.FromResult(0);
        public Task<bool> CancelRunAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<int> ClearFailuresAsync(JobType? type, CancellationToken cancellationToken) => Task.FromResult(0);
        public Task<JobRunSnapshot?> ClaimNextAsync(string workerId, CancellationToken cancellationToken) => Task.FromResult<JobRunSnapshot?>(null);
        public Task<int> RecoverStaleRunningAsync(string currentWorkerId, TimeSpan staleAfter, CancellationToken cancellationToken) => Task.FromResult(0);
        public Task UpdateProgressAsync(Guid id, int progress, string? message, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task CompleteAsync(Guid id, string? message, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task FailAsync(Guid id, string message, TimeSpan retryDelay, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IReadOnlyList<JobQueueCount>> GetQueueCountsAsync(bool hideNsfw, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JobQueueCount>>([]);
        public Task<int> PruneHistoryAsync(TimeSpan retention, CancellationToken cancellationToken) => Task.FromResult(0);
    }
}
