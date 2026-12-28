using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Prismedia.Application.Acquisition;
using Prismedia.Application.Jobs;
using Prismedia.Application.Jobs.Handlers;
using Prismedia.Application.Jobs.Handlers.Scan;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Acquisition;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// Merged-import coverage for movies and music: an acquisition linked to an entity already on disk
/// merges into the existing folder (replace-if-better for a movie's owned file, additive-only for an
/// album's tracks) instead of creating a template-derived duplicate; a payload with nothing usable
/// fails with the release blocklisted.
/// </summary>
public sealed class MovieMusicMergedImportTests : IDisposable {
    private readonly string _workRoot = Directory.CreateTempSubdirectory("prismedia-merged-import-").FullName;

    public void Dispose() {
        try {
            Directory.Delete(_workRoot, recursive: true);
        } catch {
            // best-effort temp cleanup
        }
    }

    [Fact]
    public async Task MovieUpgradeIsHeldBeforeMutationUntilReplacementHasCrashSafeRecovery() {
        await using var db = CreateContext();
        var world = await MovieWorldAsync(db, ownedFileName: "Film (2020) 720p WEB.mkv", payloadFile: "Film.2020.1080p.BluRay.mkv", releaseTitle: "Film 2020 1080p BluRay");

        await world.Engine.ImportAsync(world.Context, world.Import, CancellationToken.None);

        Assert.Equal(AcquisitionStatus.ManualImportRequired, await StatusOf(db, world.Import.Id));
        Assert.Equal("owned-bytes", await File.ReadAllTextAsync(world.OwnedFilePath));
        Assert.False(File.Exists(world.OwnedFilePath + ".prismedia-bak"));
        // No template-derived duplicate folder appeared beside the existing one.
        Assert.Single(Directory.GetDirectories(world.LibraryRoot));
    }

    [Fact]
    public async Task MovieNonUpgradeFailsAndBlocklists() {
        await using var db = CreateContext();
        var world = await MovieWorldAsync(db, ownedFileName: "Film (2020) 1080p BluRay.mkv", payloadFile: "Film.2020.720p.WEB.mkv", releaseTitle: "Film 2020 720p WEB");

        await world.Engine.ImportAsync(world.Context, world.Import, CancellationToken.None);

        Assert.Equal(AcquisitionStatus.Failed, await StatusOf(db, world.Import.Id));
        Assert.Equal(BlocklistReason.NoImportableFiles, Assert.Single(await db.AcquisitionBlocklist.AsNoTracking().ToArrayAsync()).Reason);
        Assert.Equal("owned-bytes", await File.ReadAllTextAsync(world.OwnedFilePath)); // untouched
    }

    [Fact]
    public async Task ReviewedMovieOverridesQualityHoldButStillVerifiesItsExactFile() {
        await using var db = CreateContext();
        var world = await MovieWorldAsync(db, "owned.mkv", "chosen.mkv", "Film 2020 2160p WEB");
        await world.Engine.ImportAsync(world.Context, world.Import, default);
        Assert.Equal(AcquisitionStatus.ManualImportRequired, await StatusOf(db, world.Import.Id));
        var hold = (await db.Acquisitions.AsNoTracking().SingleAsync(row => row.Id == world.Import.Id)).StatusMessage;
        Assert.Contains("chosen.mkv (1920", hold);
        Assert.True(File.Exists(Path.Combine(world.Import.ContentPath!, "chosen.mkv")));

        // Remove this fixture's old ownership so this tests an initial import, not upgrade policy.
        db.EntityFiles.RemoveRange(await db.EntityFiles.Where(file => file.EntityId == world.Import.EntityId).ToArrayAsync());
        await db.SaveChangesAsync();
        await AcquisitionTestFactory.Store(db).SetStatusAsync(world.Import.Id, AcquisitionStatus.Importing, null, default);
        var acquisition = await db.Acquisitions.SingleAsync(row => row.Id == world.Import.Id);
        await db.Entry(acquisition).ReloadAsync();
        acquisition.ImportClaimJobId = world.Context.Job.Id;
        await db.SaveChangesAsync();
        var reviewed = world.Import with { ManualFileMappings = [new("chosen.mkv", world.Import.EntityId!.Value, 0, 0)] };
        await world.Engine.ImportAsync(world.Context, reviewed, default);
        Assert.Equal(AcquisitionStatus.Importing, await StatusOf(db, world.Import.Id));
        var checkpoint = (await AcquisitionTestFactory.Store(db).GetImportContextAsync(world.Import.Id, default))!.ImportPlacementCheckpoint;
        var unit = Assert.Single(checkpoint!.Units, unit => unit.IsMedia);
        Assert.Equal("chosen.mkv", unit.SourceRelativePath);
        Assert.Equal("payload-bytes", await File.ReadAllTextAsync(unit.FinalPath!));
    }

    [Fact]
    public async Task ReviewedMovieStillHoldsWhenTheSelectedVideoFailsDecoding() {
        await using var db = CreateContext();
        var verifier = new TestVideoPayloadVerifier("The selected video failed decoding.");
        var world = await MovieWorldAsync(db, "owned.mkv", "chosen.mkv", "Film 2020 2160p WEB", verifier);
        await world.Engine.ImportAsync(world.Context, world.Import with {
            ManualFileMappings = [new("chosen.mkv", world.Import.EntityId!.Value, 0, 0)]
        }, default);
        Assert.Equal(AcquisitionStatus.ManualImportRequired, await StatusOf(db, world.Import.Id));
        Assert.Equal(Path.Combine(world.Import.ContentPath!, "chosen.mkv"), Assert.Single(verifier.Paths));
        Assert.Equal("owned-bytes", await File.ReadAllTextAsync(world.OwnedFilePath));
        Assert.True(File.Exists(Path.Combine(world.Import.ContentPath!, "chosen.mkv")));
    }

    [Fact]
    public async Task ReviewedMusicImportsOnlyMappedAudioWithTheRequestedIdentity() {
        await using var db = CreateContext();
        var world = await MusicWorldAsync(db, [], ["unknown.flac", "bonus.flac"]);
        var requested = await db.Entities.SingleAsync(entity => entity.ParentEntityId == world.Import.EntityId && entity.Title == "unknown");
        requested.Title = "Expected Song";
        await db.SaveChangesAsync();
        await world.Engine.ImportAsync(world.Context, world.Import with {
            ManualFileMappings = [new("unknown.flac", requested.Id, 0, 0)]
        }, default);
        Assert.Equal(AcquisitionStatus.Importing, await StatusOf(db, world.Import.Id));
        Assert.True(File.Exists(Path.Combine(world.AlbumFolder, "unknown.flac")));
        Assert.False(File.Exists(Path.Combine(world.AlbumFolder, "bonus.flac")));
        var checkpoint = (await AcquisitionTestFactory.Store(db).GetImportContextAsync(world.Import.Id, default))!.ImportPlacementCheckpoint;
        Assert.Equal(requested.Id, Assert.Single(checkpoint!.Units, unit => unit.IsMedia).TargetEntityId);
    }

    [Fact]
    public async Task AlbumMergeAddsOnlyMissingTracksIntoTheExistingFolder() {
        await using var db = CreateContext();
        var world = await MusicWorldAsync(db, ownedTracks: ["01 - One.flac"], payloadTracks: ["01 - One.flac", "02 - Two.flac"]);

        await world.Engine.ImportAsync(world.Context, world.Import, CancellationToken.None);

        Assert.Equal(AcquisitionStatus.Importing, await StatusOf(db, world.Import.Id));
        Assert.True(File.Exists(Path.Combine(world.AlbumFolder, "02 - Two.flac")));
        Assert.Equal("owned-bytes", await File.ReadAllTextAsync(Path.Combine(world.AlbumFolder, "01 - One.flac"))); // never replaced
        Assert.Single(Directory.GetDirectories(world.LibraryRoot)); // no duplicate artist folder
    }

    [Fact]
    public async Task AlbumMergeReportsTracksTheAlbumAlreadyHad() {
        await using var db = CreateContext();
        var world = await MusicWorldAsync(db, ownedTracks: ["31 - One.flac"], payloadTracks: ["02 - Two.flac"]);
        // Two came from this release; One arrived earlier from another download and is no longer wanted.
        await File.WriteAllTextAsync(Path.Combine(world.Import.ContentPath!, "01 - One.flac"), "payload-bytes");
        await File.WriteAllTextAsync(Path.Combine(world.Import.ContentPath!, "03 - Bonus.flac"), "payload-bytes");

        await world.Engine.ImportAsync(world.Context, world.Import, CancellationToken.None);

        var checkpoint = (await AcquisitionTestFactory.Store(db).GetImportContextAsync(world.Import.Id, default))!.ImportPlacementCheckpoint!;
        Assert.Equal("Added 1 of 3 downloaded tracks. The album already had 1 of them and kept its own copy. 1 did not match a requested track.",
            checkpoint.SuccessMessage);
        var kept = Assert.Single(checkpoint.ImportFileLedger!.Files, file => file.Status == AcquisitionImportFileStatus.Skipped);
        Assert.Equal("01 - One.flac", kept.SourceRelativePath);
        Assert.Equal(AcquisitionImportDecision.SkipExisting, kept.Decision);
        Assert.Equal("owned-bytes", await File.ReadAllTextAsync(Path.Combine(world.AlbumFolder, "31 - One.flac")));
    }

    [Fact]
    public async Task AlbumWithNothingNewFailsAndBlocklists() {
        await using var db = CreateContext();
        var world = await MusicWorldAsync(db, ownedTracks: ["01 - One.flac"], payloadTracks: ["01 - One.flac"]);

        await world.Engine.ImportAsync(world.Context, world.Import, CancellationToken.None);

        Assert.Equal(AcquisitionStatus.Failed, await StatusOf(db, world.Import.Id));
        Assert.Equal(BlocklistReason.NoImportableFiles, Assert.Single(await db.AcquisitionBlocklist.AsNoTracking().ToArrayAsync()).Reason);
    }

    [Fact]
    public async Task AlbumWithOnlyNewCoverDoesNotMutateArtworkBeforeNothingUsableFailure() {
        await using var db = CreateContext();
        var world = await MusicWorldAsync(
            db,
            ownedTracks: ["01 - One.flac"],
            payloadTracks: ["01 - One.flac"],
            payloadCompanions: ["cover.jpg"]);

        await world.Engine.ImportAsync(world.Context, world.Import, CancellationToken.None);

        Assert.Equal(AcquisitionStatus.Failed, await StatusOf(db, world.Import.Id));
        Assert.False(File.Exists(Path.Combine(world.AlbumFolder, "cover.jpg")));
        Assert.Equal(BlocklistReason.NoImportableFiles, Assert.Single(await db.AcquisitionBlocklist.AsNoTracking().ToArrayAsync()).Reason);
    }

    [Fact]
    public async Task ReviewedAlbumReplacementStagesThenReplacesTheWholeOwnedFolder() {
        await using var db = CreateContext();
        var world = await MusicWorldAsync(
            db,
            ownedTracks: ["01 - Old.flac", "02 - Removed.flac"],
            payloadTracks: ["01 - New.flac", "02 - New.flac"]);
        var child = await db.Acquisitions.SingleAsync(row => row.Id == world.Import.Id);
        var parentId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Acquisitions.Add(new AcquisitionRow {
            Id = parentId,
            Kind = EntityKind.AudioLibrary,
            EntityId = child.EntityId,
            Status = AcquisitionStatus.Imported,
            Title = child.Title,
            Author = "The Artist",
            FinalSourcePath = world.AlbumFolder,
            OwnedMediaQuality = AudioQuality.Lossy.ToCode(),
            UpgradeQualityCaptured = true,
            CreatedAt = now.AddDays(-1),
            UpdatedAt = now.AddDays(-1)
        });
        child.UpgradeOfAcquisitionId = parentId;
        await db.SaveChangesAsync();
        var replacementImport = world.Import with { UpgradeOfAcquisitionId = parentId };

        await world.Engine.ImportAsync(world.Context, replacementImport, CancellationToken.None);

        Assert.Equal(
            AcquisitionStatus.Importing,
            (await db.Acquisitions.AsNoTracking().SingleAsync(row => row.Id == child.Id)).Status);
        var parent = await db.Acquisitions.AsNoTracking().SingleAsync(row => row.Id == parentId);
        Assert.Equal(AudioQuality.Lossless.ToCode(), parent.OwnedMediaQuality);
        Assert.False(File.Exists(Path.Combine(world.AlbumFolder, "01 - Old.flac")));
        Assert.False(File.Exists(Path.Combine(world.AlbumFolder, "02 - Removed.flac")));
        Assert.Equal("payload-bytes", await File.ReadAllTextAsync(Path.Combine(world.AlbumFolder, "01 - New.flac")));
        Assert.Equal("payload-bytes", await File.ReadAllTextAsync(Path.Combine(world.AlbumFolder, "02 - New.flac")));
        Assert.Single(Directory.GetDirectories(Path.GetDirectoryName(world.AlbumFolder)!, "*.prismedia-bak-*"));
        Assert.Contains(await db.AcquisitionHistory.AsNoTracking().ToArrayAsync(), row =>
            row.AcquisitionId == parentId && row.Event == AcquisitionHistoryEvent.Upgraded);
    }

    private sealed record MovieWorld(MovieAcquisitionImportEngine Engine, JobContext Context, AcquisitionImportContext Import, string LibraryRoot, string OwnedFilePath);

    private sealed record MusicWorld(MusicAcquisitionImportEngine Engine, JobContext Context, AcquisitionImportContext Import, string LibraryRoot, string AlbumFolder);

    private async Task<MovieWorld> MovieWorldAsync(PrismediaDbContext db, string ownedFileName, string payloadFile, string releaseTitle, TestVideoPayloadVerifier? verifier = null) {
        var libraryRoot = Directory.CreateDirectory(Path.Combine(_workRoot, "movies")).FullName;
        var movieFolder = Directory.CreateDirectory(Path.Combine(libraryRoot, "Film (2020) [existing]")).FullName;
        var ownedFilePath = Path.Combine(movieFolder, ownedFileName);
        await File.WriteAllTextAsync(ownedFilePath, "owned-bytes");

        var payloadRoot = Directory.CreateDirectory(Path.Combine(_workRoot, "download-movie", "release")).FullName;
        await File.WriteAllTextAsync(Path.Combine(payloadRoot, payloadFile), "payload-bytes");

        // A movie owns both its folder provenance and its playable payload directly. The old
        // Movie -> Video wrapper fixture hid the direct playable topology this import exercises.
        var movieId = AddFolderEntity(db, EntityKind.Movie.ToCode(), null, null, movieFolder);
        AddSourceFile(db, movieId, ownedFilePath);
        var acquisitionId = await AddAcquisitionAsync(db, EntityKind.Movie, movieId, "Film", releaseTitle);

        var store = AcquisitionTestFactory.Store(db);
        var engine = new MovieAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            new MergedImportTestSupport.SingleRootPersistence(libraryRoot),
            new DownloadPayloadReader(),
            new ImportFileMover(new TestFileMutationGuard()),
            new DownloadClientCleanupService(store, new MergedImportTestSupport.ThrowingClientConfigStore(), new MergedImportTestSupport.ThrowingClientFactory(), NullLogger<DownloadClientCleanupService>.Instance),
            new EfImportTargetIndex(db),
            new EfAcquisitionBlocklistStore(db),
            new EfAcquisitionHistoryStore(db),
            new ExistingReadyMaterializer(),
            new MergedImportTestSupport.VideoProbe(),
            NullLogger<MovieAcquisitionImportEngine>.Instance, verifier ?? new TestVideoPayloadVerifier());

        var import = new AcquisitionImportContext(
            acquisitionId, "Film", Author: null, Series: null, Year: 2020, PosterUrl: null,
            ExternalIdentity: null, ProfileId: null, ContentPath: payloadRoot,
            ClientItemId: null, DownloadClientConfigId: null, Kind: EntityKind.Movie, EntityId: movieId);

        return new MovieWorld(engine, JobContextFor(db, acquisitionId, JobType.AcquisitionImport), import, libraryRoot, ownedFilePath);
    }

    private async Task<MusicWorld> MusicWorldAsync(
        PrismediaDbContext db,
        string[] ownedTracks,
        string[] payloadTracks,
        string[]? payloadCompanions = null) {
        var libraryRoot = Directory.CreateDirectory(Path.Combine(_workRoot, "music")).FullName;
        var artistFolder = Directory.CreateDirectory(Path.Combine(libraryRoot, "The Artist [existing]")).FullName;
        var albumFolder = Directory.CreateDirectory(Path.Combine(artistFolder, "Album [existing]")).FullName;

        var artistId = AddFolderEntity(db, EntityKind.MusicArtist.ToCode(), null, null, artistFolder);
        var albumId = AddFolderEntity(db, EntityKind.AudioLibrary.ToCode(), artistId, null, albumFolder);
        var position = 1;
        foreach (var track in ownedTracks) {
            var trackPath = Path.Combine(albumFolder, track);
            await File.WriteAllTextAsync(trackPath, "owned-bytes");
            var trackId = AddEntity(db, EntityKind.AudioTrack.ToCode(), albumId, position++);
            db.Entities.Local.Single(entity => entity.Id == trackId).Title = Path.GetFileNameWithoutExtension(track);
            AddSourceFile(db, trackId, trackPath);
        }

        // The selected release is evaluated against the album's durable requested children. Mark
        // matching owned rows wanted for the nothing-new cases, and materialize fileless phantoms for
        // tracks that the payload can genuinely add.
        foreach (var track in payloadTracks) {
            var title = Path.GetFileNameWithoutExtension(track);
            var normalizedTitle = AudioTrackTitleText.Normalize(title);
            var requested = db.Entities.Local.FirstOrDefault(entity =>
                entity.ParentEntityId == albumId
                && entity.KindCode == EntityKind.AudioTrack.ToCode()
                && AudioTrackTitleText.Normalize(entity.Title) == normalizedTitle);
            if (requested is null) {
                var requestedId = AddEntity(db, EntityKind.AudioTrack.ToCode(), albumId, position++);
                requested = db.Entities.Local.Single(entity => entity.Id == requestedId);
                requested.Title = title;
            }
            requested.IsWanted = true;
        }

        var payloadRoot = Directory.CreateDirectory(Path.Combine(_workRoot, "download-music", "release")).FullName;
        foreach (var track in payloadTracks) {
            await File.WriteAllTextAsync(Path.Combine(payloadRoot, track), "payload-bytes");
        }
        foreach (var companion in payloadCompanions ?? []) {
            await File.WriteAllTextAsync(Path.Combine(payloadRoot, companion), "companion-bytes");
        }

        var acquisitionId = await AddAcquisitionAsync(db, EntityKind.AudioLibrary, albumId, "Album", "Artist - Album FLAC");

        var store = AcquisitionTestFactory.Store(db);
        var engine = new MusicAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            new MergedImportTestSupport.SingleRootPersistence(libraryRoot),
            new DownloadPayloadReader(),
            new ImportFileMover(new TestFileMutationGuard()),
            new DownloadClientCleanupService(store, new MergedImportTestSupport.ThrowingClientConfigStore(), new MergedImportTestSupport.ThrowingClientFactory(), NullLogger<DownloadClientCleanupService>.Instance),
            new EfImportTargetIndex(db),
            new EfAcquisitionBlocklistStore(db),
            new EfAcquisitionHistoryStore(db),
            new ExistingReadyMaterializer(),
            NullLogger<MusicAcquisitionImportEngine>.Instance);

        var import = new AcquisitionImportContext(
            acquisitionId, "Album", Author: "The Artist", Series: null, Year: null, PosterUrl: null,
            ExternalIdentity: null, ProfileId: null, ContentPath: payloadRoot,
            ClientItemId: null, DownloadClientConfigId: null, Kind: EntityKind.AudioLibrary, EntityId: albumId);

        return new MusicWorld(engine, JobContextFor(db, acquisitionId, JobType.AcquisitionImport), import, libraryRoot, albumFolder);
    }

    private static async Task<Guid> AddAcquisitionAsync(PrismediaDbContext db, EntityKind kind, Guid entityId, string title, string releaseTitle) {
        var acquisitionId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Acquisitions.Add(new AcquisitionRow {
            Id = acquisitionId, Status = AcquisitionStatus.Importing, Title = title, Kind = kind, EntityId = entityId,
            ExternalIdsJson = "{}", SourceUrlsJson = "[]", CreatedAt = now, UpdatedAt = now
        });
        await db.SaveChangesAsync();
        await AcquisitionTestFactory.Store(db).SetSelectedReleaseAsync(
            acquisitionId, new SelectedRelease(releaseTitle, "Indexer", "hash-1"), CancellationToken.None);
        return acquisitionId;
    }

    private static Guid AddEntity(PrismediaDbContext db, string kindCode, Guid? parent, int? sortOrder) {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(new EntityRow {
            Id = id, KindCode = kindCode, Title = kindCode, ParentEntityId = parent,
            SortOrder = sortOrder, CreatedAt = now, UpdatedAt = now
        });
        return id;
    }

    private static Guid AddFolderEntity(
        PrismediaDbContext db,
        string kindCode,
        Guid? parent,
        int? sortOrder,
        string folderPath) {
        var id = AddEntity(db, kindCode, parent, sortOrder);
        db.EntitySources.Add(new EntitySourceRow {
            EntityId = id,
            Code = EntitySourceCode.Folder.ToCode(),
            Value = folderPath,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        return id;
    }

    private static void AddSourceFile(PrismediaDbContext db, Guid entityId, string sourcePath) {
        var now = DateTimeOffset.UtcNow;
        db.EntityFiles.Add(new EntityFileRow {
            Id = Guid.NewGuid(), EntityId = entityId, Role = EntityFileRole.Source, Path = sourcePath,
            CreatedAt = now, UpdatedAt = now
        });
    }

    private static JobContext JobContextFor(PrismediaDbContext db, Guid acquisitionId, JobType type) {
        var now = DateTimeOffset.UtcNow;
        var jobId = Guid.NewGuid();
        db.Acquisitions.Local.Single(row => row.Id == acquisitionId).ImportClaimJobId = jobId;
        db.SaveChanges();
        var job = new JobRunSnapshot(jobId, type, JobRunStatus.Running, 0, null, "{}", null, null, null, now, now, null);
        return new JobContext(job, new MergedImportTestSupport.RecordingJobQueue());
    }

    private static async Task<AcquisitionStatus> StatusOf(PrismediaDbContext db, Guid acquisitionId) =>
        await db.Acquisitions.AsNoTracking().Where(row => row.Id == acquisitionId).Select(row => row.Status).SingleAsync();

    private static PrismediaDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PrismediaDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class ExistingReadyMaterializer : IImportedEntityMaterializer {
        public Task<ImportedEntityMaterializationResult> MaterializeAsync(
            EntityKind kind,
            JobContext context,
            ImportedEntityMaterializationRequest request,
            CancellationToken cancellationToken) => Task.FromResult(
                new ImportedEntityMaterializationResult(
                    request.EntityId is { } id ? [new ImportedEntityReference(id, kind)] : [],
                    [],
                    request.PlacedMediaPaths,
                    [],
                    []));
    }
}
