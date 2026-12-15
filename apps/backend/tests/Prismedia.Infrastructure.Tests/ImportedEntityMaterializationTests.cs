using System.Text.Json;
using System.IO.Compression;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Prismedia.Application.Acquisition;
using Prismedia.Application.Entities;
using Prismedia.Application.Jobs;
using Prismedia.Application.Jobs.Handlers;
using Prismedia.Application.Jobs.Handlers.Probe;
using Prismedia.Application.Jobs.Handlers.Scan;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Application.Jobs.Scanning;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Media;
using Prismedia.Infrastructure.Acquisition;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Jobs;
using Prismedia.Infrastructure.Media.Adapters;
using Prismedia.Infrastructure.Media.Persistence;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// Import readiness coverage for every first-party non-TV acquisition engine. Each engine must bind
/// its existing Wanted Entity to real Source ownership before it writes Imported; TV has its own
/// checkpoint/materializer suite because one file may satisfy several episode Entities.
/// </summary>
public sealed partial class ImportedEntityMaterializationTests : IDisposable {
    private readonly string _workRoot = Directory.CreateTempSubdirectory("prismedia-import-ready-").FullName;

    public void Dispose() {
        try {
            Directory.Delete(_workRoot, recursive: true);
        } catch {
            // best-effort test cleanup
        }
    }

    [Fact]
    public async Task ReconciliationUsesAcquisitionScopedNodeKeysForSharedStructuralRoots() {
        var seriesId = Guid.NewGuid();
        var firstEpisodeId = Guid.NewGuid();
        var secondEpisodeId = Guid.NewGuid();
        var firstAcquisitionId = Guid.NewGuid();
        var secondAcquisitionId = Guid.NewGuid();
        var graphId = Guid.NewGuid();
        var queue = new MergedImportTestSupport.RecordingJobQueue();

        await ImportedEntityReconciliation.EnqueueAsync(
            JobContext(Guid.NewGuid(), queue, graphId),
            new ImportedEntityMaterializationResult(
                [new ImportedEntityReference(firstEpisodeId, EntityKind.VideoEpisode)],
                [],
                [],
                [],
                [],
                [new ImportedEntityReference(seriesId, EntityKind.VideoSeries)]),
            AcquisitionFinalizeJobPayload.Create(firstAcquisitionId, BookQualityRank.Floor, null),
            CancellationToken.None);
        await ImportedEntityReconciliation.EnqueueAsync(
            JobContext(Guid.NewGuid(), queue, graphId),
            new ImportedEntityMaterializationResult(
                [new ImportedEntityReference(secondEpisodeId, EntityKind.VideoEpisode)],
                [],
                [],
                [],
                [],
                [new ImportedEntityReference(seriesId, EntityKind.VideoSeries)]),
            AcquisitionFinalizeJobPayload.Create(secondAcquisitionId, BookQualityRank.Floor, null),
            CancellationToken.None);

        var reconciliations = queue.Enqueued
            .Where(request => request.Type == JobType.ReconcileEntity)
            .ToArray();
        Assert.Equal(2, reconciliations.Length);
        Assert.All(reconciliations, request => Assert.Equal(seriesId.ToString(), request.TargetEntityId));
        Assert.NotEqual(reconciliations[0].NodeKey, reconciliations[1].NodeKey);
        Assert.Contains(firstAcquisitionId.ToString(), reconciliations[0].NodeKey, StringComparison.Ordinal);
        Assert.Contains(secondAcquisitionId.ToString(), reconciliations[1].NodeKey, StringComparison.Ordinal);
    }

    [Fact]
    public async Task VideoRescanCannotFulfillAnUnrelatedWantedEpisodeFromASharedFilesOldNumber() {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "tv-rescan")).FullName;
        var seriesPath = Directory.CreateDirectory(Path.Combine(rootPath, "Show")).FullName;
        var seasonPath = Directory.CreateDirectory(Path.Combine(seriesPath, "Season 01")).FullName;
        var filePath = Path.Combine(seasonPath, "Show.S01E01.mkv");
        await File.WriteAllTextAsync(filePath, "shared-video-bytes");
        var root = new RootPersistence(rootPath, scanVideos: true);
        var seriesId = AddWantedEntity(db, EntityKind.VideoSeries, "Show");
        var seasonId = AddWantedEntity(db, EntityKind.VideoSeason, "Season 1", seriesId, 1);
        foreach (var (id, path) in new[] { (seriesId, seriesPath), (seasonId, seasonPath) }) {
            db.Entities.Local.Single(entity => entity.Id == id).IsWanted = false;
            db.EntitySources.Add(new EntitySourceRow {
                EntityId = id, Code = EntitySourceCode.Folder.ToCode(), Value = path,
                UpdatedAt = DateTimeOffset.UtcNow
            });
        }
        var wantedId = AddWantedEntity(db, EntityKind.VideoEpisode, "Different Story", seasonId, 1);
        var ownerIds = new[] {
            AddWantedEntity(db, EntityKind.VideoEpisode, "First Story", seasonId, 5),
            AddWantedEntity(db, EntityKind.VideoEpisode, "Second Story", seasonId, 6)
        };
        foreach (var ownerId in ownerIds) {
            db.Entities.Local.Single(entity => entity.Id == ownerId).IsWanted = false;
            db.EntityFiles.Add(new EntityFileRow {
                Id = Guid.NewGuid(), EntityId = ownerId, Role = EntityFileRole.Source, Path = filePath
            });
        }
        await db.SaveChangesAsync();
        var sourceIds = await db.EntityFiles.Select(source => source.Id).ToArrayAsync();
        var persistence = new LibraryScanPersistenceService(db);
        var scan = new ScanLibraryJobHandler(NullLogger<ScanLibraryJobHandler>.Instance,
            Discovery(), root, persistence, persistence, acquisitionHints: new AcquisitionHintApplier(db));
        var now = DateTimeOffset.UtcNow;
        var job = new JobRunSnapshot(Guid.NewGuid(), JobType.ScanLibrary, JobRunStatus.Running, 0, null,
            JsonSerializer.Serialize(new { libraryRootId = root.Root.Id }), null, null, null, now, now, null);

        await scan.HandleAsync(new JobContext(job, new MergedImportTestSupport.RecordingJobQueue()), default);

        Assert.True((await db.Entities.AsNoTracking().SingleAsync(entity => entity.Id == wantedId)).IsWanted);
        Assert.Equal(ownerIds.Order(), (await db.EntityFiles.Select(source => source.EntityId).ToArrayAsync()).Order());
        Assert.Equal(sourceIds.Order(), (await db.EntityFiles.Select(source => source.Id).ToArrayAsync()).Order());
        Assert.Equal(new[] { 5, 6 }, await db.Entities.Where(entity => ownerIds.Contains(entity.Id))
            .OrderBy(entity => entity.SortOrder).Select(entity => entity.SortOrder!.Value).ToArrayAsync());
    }

    [Fact]
    public async Task BookImportBindsWantedEntityBeforeImported() {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "books")).FullName;
        var payloadPath = Directory.CreateDirectory(Path.Combine(_workRoot, "book-download")).FullName;
        var sourcePath = Path.Combine(payloadPath, "Novel.epub");
        await File.WriteAllTextAsync(sourcePath, "epub-bytes");
        var root = new RootPersistence(rootPath, scanBooks: true);
        var unrelatedPath = Path.Combine(rootPath, "Unrelated.epub");
        await File.WriteAllTextAsync(unrelatedPath, "existing-book");
        var unrelatedId = AddSourceEntity(db, EntityKind.Book, "Unrelated", unrelatedPath);
        var wantedId = await SeedWantedAcquisitionAsync(db, EntityKind.Book, "Novel");
        var store = AcquisitionTestFactory.Store(db);
        var materializer = BookMaterializer(db, root);
        var engine = new BookAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            root,
            new SingleBookPlanner(sourcePath),
            new ImportFileMover(new TestFileMutationGuard()),
            materializer,
            Torrents(store),
            new EfAcquisitionHistoryStore(db),
            NullLogger<BookAcquisitionImportEngine>.Instance);
        var import = ImportContext(db, EntityKind.Book, wantedId, "Novel", payloadPath, author: "Author");

        var queue = new MergedImportTestSupport.RecordingJobQueue();
        await engine.ImportAsync(JobContext(db, import.Id, queue), import, CancellationToken.None);

        var entity = await db.Entities.AsNoTracking().SingleAsync(row => row.Id == wantedId);
        Assert.False(entity.IsWanted);
        Assert.True(await HasSourceInSubtreeAsync(db, wantedId));
        Assert.True(await db.Entities.AsNoTracking().AnyAsync(row => row.Id == unrelatedId));
        Assert.DoesNotContain(queue.Enqueued, request => request.Type == JobType.ScanBook);
        Assert.Contains(queue.Enqueued, request =>
            request.Type == JobType.ReconcileEntity && request.TargetEntityId == wantedId.ToString());
        Assert.Equal(AcquisitionStatus.Importing, await StatusOfAsync(db, import.Id));
    }

    [Fact]
    public async Task ComicInstallmentImportBindsTheExactWantedArchiveThroughComicScanning() {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "comics")).FullName;
        var payloadPath = Directory.CreateDirectory(Path.Combine(_workRoot, "comic-download")).FullName;
        var sourcePath = Path.Combine(payloadPath, "Chapter 83.cbz");
        CreateComicArchive(sourcePath);
        var root = new RootPersistence(rootPath, scanBooks: true);
        AddLibraryRoot(db, root.Root);
        var seriesId = AddWantedEntity(db, EntityKind.ComicSeries, "Witch Hat Atelier");
        db.Entities.Local.Single(entity => entity.Id == seriesId).IsWanted = false;
        var installmentId = AddWantedEntity(
            db,
            EntityKind.ComicInstallment,
            "Chapter 83",
            parentId: seriesId,
            sortOrder: 83);
        await AddAcquisitionAsync(db, EntityKind.ComicInstallment, installmentId, "Chapter 83");
        await db.SaveChangesAsync();
        var store = AcquisitionTestFactory.Store(db);
        var engine = new BookAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            root,
            new SingleTargetPlanner(sourcePath, Path.Combine("Witch Hat Atelier", "Chapter 83.cbz")),
            new ImportFileMover(new TestFileMutationGuard()),
            ComicMaterializer(db, root),
            Torrents(store),
            new EfAcquisitionHistoryStore(db),
            NullLogger<BookAcquisitionImportEngine>.Instance);
        var import = ImportContext(
            db,
            EntityKind.ComicInstallment,
            installmentId,
            "Chapter 83",
            payloadPath,
            series: "Witch Hat Atelier");

        var queue = new MergedImportTestSupport.RecordingJobQueue();
        await engine.ImportAsync(JobContext(db, import.Id, queue), import, CancellationToken.None);

        var installments = await db.Entities.AsNoTracking()
            .Where(entity => entity.KindCode == EntityKind.ComicInstallment.ToCode())
            .ToArrayAsync();
        var installment = Assert.Single(installments);
        Assert.Equal(installmentId, installment.Id);
        Assert.Equal(seriesId, installment.ParentEntityId);
        Assert.False(installment.IsWanted);
        Assert.True(await db.EntityFiles.AsNoTracking().AnyAsync(file =>
            file.EntityId == installmentId
            && file.Role == EntityFileRole.Source
            && file.Path.EndsWith("Chapter 83.cbz", StringComparison.Ordinal)));
        Assert.Contains(queue.Enqueued, request =>
            request.Type == JobType.ReconcileEntity
            && request.TargetEntityId == seriesId.ToString());
        Assert.Equal(AcquisitionStatus.Importing, await StatusOfAsync(db, import.Id));
    }

    [Fact]
    public async Task ComicInstallmentImportHoldsMultipleArchivesForManualReview() {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "comic-ambiguous-library")).FullName;
        var payloadPath = Directory.CreateDirectory(Path.Combine(_workRoot, "comic-ambiguous-download")).FullName;
        var first = Path.Combine(payloadPath, "Chapter 83.cbz");
        var second = Path.Combine(payloadPath, "Chapter 84.cbz");
        CreateComicArchive(first);
        CreateComicArchive(second);
        var root = new RootPersistence(rootPath, scanBooks: true);
        var installmentId = await SeedWantedAcquisitionAsync(db, EntityKind.ComicInstallment, "Chapter 83");
        var store = AcquisitionTestFactory.Store(db);
        var engine = new BookAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            root,
            new MultipleTargetPlanner(first, second),
            new ImportFileMover(new TestFileMutationGuard()),
            new FailingMaterializer(),
            Torrents(store),
            new EfAcquisitionHistoryStore(db),
            NullLogger<BookAcquisitionImportEngine>.Instance);
        var import = ImportContext(
            db,
            EntityKind.ComicInstallment,
            installmentId,
            "Chapter 83",
            payloadPath,
            series: "Witch Hat Atelier");

        await engine.ImportAsync(JobContext(db, import.Id), import, CancellationToken.None);

        Assert.Equal(AcquisitionStatus.ManualImportRequired, await StatusOfAsync(db, import.Id));
        Assert.False(Directory.Exists(Path.Combine(rootPath, "Witch Hat Atelier")));
    }

    [Fact]
    public async Task AudiobookImportFulfillsAnExistingReadableBookBeforeReadiness() {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "mixed-book")).FullName;
        var bookFolder = Directory.CreateDirectory(Path.Combine(rootPath, "Author", "Novel")).FullName;
        var readablePath = Path.Combine(bookFolder, "Novel.epub");
        await File.WriteAllTextAsync(readablePath, "epub-bytes");
        var payloadPath = Directory.CreateDirectory(Path.Combine(_workRoot, "audiobook-download")).FullName;
        var audiobookPath = Path.Combine(payloadPath, "Novel.m4b");
        await File.WriteAllTextAsync(audiobookPath, "audiobook-bytes");
        var root = new RootPersistence(rootPath, scanBooks: true);
        AddLibraryRoot(db, root.Root);
        var bookId = AddSourceEntity(db, EntityKind.Book, "Novel", readablePath);
        db.Entities.Local.Single(entity => entity.Id == bookId).IsWanted = true;
        var acquisitionId = await AddAcquisitionAsync(db, EntityKind.Book, bookId, "Novel");
        db.Acquisitions.Local.Single(acquisition => acquisition.Id == acquisitionId).BookRendition = BookRendition.Audiobook;
        await db.SaveChangesAsync();
        var store = AcquisitionTestFactory.Store(db);
        var engine = new BookAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            root,
            new SingleBookPlanner(audiobookPath),
            new ImportFileMover(new TestFileMutationGuard()),
            BookMaterializer(db, root),
            Torrents(store),
            new EfAcquisitionHistoryStore(db),
            NullLogger<BookAcquisitionImportEngine>.Instance);
        var import = ImportContext(db, EntityKind.Book, bookId, "Novel", payloadPath, author: "Author") with {
            BookRendition = BookRendition.Audiobook
        };

        var queue = new MergedImportTestSupport.RecordingJobQueue();
        await engine.ImportAsync(JobContext(db, import.Id, queue), import, CancellationToken.None);

        var book = await db.Entities.AsNoTracking().SingleAsync(entity => entity.Id == bookId);
        Assert.False(book.IsWanted);
        var audiobookTrackIds = await db.Entities.AsNoTracking()
            .Where(entity => entity.ParentEntityId == bookId && entity.KindCode == EntityKind.AudioTrack.ToCode())
            .Select(entity => entity.Id)
            .ToArrayAsync();
        Assert.NotEmpty(audiobookTrackIds);
        Assert.True(await db.EntityFiles.AsNoTracking().AnyAsync(file =>
            audiobookTrackIds.Contains(file.EntityId)
            && file.Role == EntityFileRole.Source
            && file.Path.EndsWith(".m4b", StringComparison.OrdinalIgnoreCase)));
        var reconciliation = Assert.Single(queue.Enqueued, request =>
            request.Type == JobType.ReconcileEntity && request.PayloadJson is not null);
        Assert.Same(
            AudiobookReleaseShape.SingleM4b,
            AcquisitionFinalizeJobPayload.Parse(reconciliation.PayloadJson!).OwnedAudiobookShape());
        Assert.Equal(AcquisitionStatus.Importing, await StatusOfAsync(db, import.Id));
    }

    [Fact]
    public async Task ReviewedAudiobookUpgradeReplacesTheOwnedTrackFolderAsOneRendition() {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "audiobook-replacement")).FullName;
        var bookFolder = Directory.CreateDirectory(Path.Combine(rootPath, "Author", "Novel")).FullName;
        var oldFirst = Path.Combine(bookFolder, "01 - Old.mp3");
        var oldSecond = Path.Combine(bookFolder, "02 - Removed.mp3");
        var readableEdition = Path.Combine(bookFolder, "Novel.epub");
        await File.WriteAllTextAsync(oldFirst, "old-one");
        await File.WriteAllTextAsync(oldSecond, "old-two");
        await File.WriteAllTextAsync(readableEdition, "readable-edition");
        var payloadPath = Directory.CreateDirectory(Path.Combine(_workRoot, "audiobook-replacement-download")).FullName;
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "01 - New.mp3"), "new-one");
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "02 - New.mp3"), "new-two");

        var root = new RootPersistence(rootPath, scanBooks: true);
        AddLibraryRoot(db, root.Root);
        var bookId = AddWantedEntity(db, EntityKind.Book, "Novel");
        db.Entities.Local.Single(entity => entity.Id == bookId).IsWanted = false;
        db.EntitySources.Add(new EntitySourceRow {
            EntityId = bookId,
            Code = EntitySourceCode.Folder.ToCode(),
            Value = bookFolder,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        var oldFirstId = AddSourceEntity(db, EntityKind.AudioTrack, "Old one", oldFirst, bookId);
        var oldSecondId = AddSourceEntity(db, EntityKind.AudioTrack, "Old two", oldSecond, bookId);
        var now = DateTimeOffset.UtcNow;
        var parentId = Guid.NewGuid();
        var childId = Guid.NewGuid();
        db.Acquisitions.AddRange(
            new AcquisitionRow {
                Id = parentId,
                EntityId = bookId,
                Kind = EntityKind.Book,
                BookRendition = BookRendition.Audiobook,
                Status = AcquisitionStatus.Imported,
                Title = "Novel",
                Author = "Author",
                FinalSourcePath = bookFolder,
                ExternalIdsJson = "{}",
                SourceUrlsJson = "[]",
                UpgradeQualityCaptured = true,
                CreatedAt = now.AddDays(-1),
                UpdatedAt = now.AddDays(-1)
            },
            new AcquisitionRow {
                Id = childId,
                EntityId = bookId,
                Kind = EntityKind.Book,
                BookRendition = BookRendition.Audiobook,
                Status = AcquisitionStatus.Importing,
                Title = "Novel",
                Author = "Author",
                UpgradeOfAcquisitionId = parentId,
                SelectedReleaseJson = JsonSerializer.Serialize(
                    new SelectedRelease("Reviewed audiobook", "Indexer", "release", ManualPick: true)),
                ExternalIdsJson = "{}",
                SourceUrlsJson = "[]",
                CreatedAt = now,
                UpdatedAt = now
            });
        db.DownloadTransfers.Add(new DownloadTransferRow {
            Id = Guid.NewGuid(),
            AcquisitionId = childId,
            ClientItemId = "release",
            ContentPath = payloadPath,
            Progress = 1,
            CreatedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        var store = AcquisitionTestFactory.Store(db);
        var engine = new BookAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            root,
            new AcquisitionImportPlanner(),
            new ImportFileMover(new TestFileMutationGuard()),
            new FailingMaterializer(),
            Torrents(store),
            new EfAcquisitionHistoryStore(db),
            NullLogger<BookAcquisitionImportEngine>.Instance);
        var import = new AcquisitionImportContext(
            childId,
            "Novel",
            "Author",
            Series: null,
            Year: null,
            PosterUrl: null,
            ExternalIdentity: null,
            ProfileId: null,
            ContentPath: payloadPath,
            ClientItemId: null,
            DownloadClientConfigId: null,
            Kind: EntityKind.Book,
            EntityId: bookId,
            BookRendition: BookRendition.Audiobook,
            UpgradeOfAcquisitionId: parentId);
        var queue = new MergedImportTestSupport.RecordingJobQueue();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.ImportAsync(JobContext(db, childId, queue), import, CancellationToken.None));

        Assert.Equal("old-one", await File.ReadAllTextAsync(oldFirst));
        Assert.Equal("old-two", await File.ReadAllTextAsync(oldSecond));
        Assert.False(File.Exists(Path.Combine(bookFolder, "01 - New.mp3")));
        Assert.Equal("readable-edition", await File.ReadAllTextAsync(readableEdition));
        Assert.Single(Directory.GetDirectories(Path.GetDirectoryName(bookFolder)!, "*.prismedia-new-*"));
        Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(bookFolder)!, "*.prismedia-bak-*"));

        var persisted = Assert.IsType<ImportPlacementCheckpoint>(
            (await store.GetImportContextAsync(childId, CancellationToken.None))?.ImportPlacementCheckpoint);
        await store.SetStatusAsync(
            childId,
            AcquisitionStatus.Failed,
            "Synthetic materialization failure.",
            CancellationToken.None);
        var retryJobId = Guid.NewGuid();
        Assert.True(await store.TryClaimImportPlacementCheckpointAsync(
            childId,
            persisted,
            retryJobId,
            CancellationToken.None));
        var retryEngine = new BookAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            root,
            new AcquisitionImportPlanner(),
            new ImportFileMover(new TestFileMutationGuard()),
            BookMaterializer(db, root),
            Torrents(store),
            new EfAcquisitionHistoryStore(db),
            NullLogger<BookAcquisitionImportEngine>.Instance);

        await retryEngine.ImportAsync(
            JobContext(retryJobId, queue),
            import with { ImportPlacementCheckpoint = persisted with { ClaimJobId = retryJobId } },
            CancellationToken.None);

        Assert.False(File.Exists(oldFirst));
        Assert.False(File.Exists(oldSecond));
        Assert.Equal("new-one", await File.ReadAllTextAsync(Path.Combine(bookFolder, "01 - New.mp3")));
        Assert.Equal("new-two", await File.ReadAllTextAsync(Path.Combine(bookFolder, "02 - New.mp3")));
        Assert.Equal("readable-edition", await File.ReadAllTextAsync(readableEdition));
        Assert.Single(Directory.GetDirectories(Path.GetDirectoryName(bookFolder)!, "*.prismedia-bak-*"));
        Assert.False(await db.Entities.AsNoTracking().AnyAsync(entity =>
            entity.Id == oldFirstId || entity.Id == oldSecondId));
        var reconciliation = Assert.Single(queue.Enqueued, request =>
            request.Type == JobType.ReconcileEntity && request.PayloadJson is not null);
        var finalization = AcquisitionFinalizeJobPayload.Parse(reconciliation.PayloadJson!);
        Assert.Equal(parentId, finalization.UpgradeParentAcquisitionId);
        Assert.Equal(childId, finalization.AcquisitionId);
        Assert.Same(
            AudiobookReleaseShape.ChapterFiles,
            (await db.Acquisitions.AsNoTracking().SingleAsync(row => row.Id == parentId)).AudiobookShape);
    }

    [Fact]
    public async Task AutomaticAudiobookUpgradeWithoutBetterChapterStructureKeepsTheOwnedFiles() {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "audiobook-no-upgrade")).FullName;
        var bookFolder = Directory.CreateDirectory(Path.Combine(rootPath, "Author", "Novel")).FullName;
        var owned = Path.Combine(bookFolder, "Novel-Part01.mp3");
        await File.WriteAllTextAsync(owned, "owned-part");
        var payloadPath = Directory.CreateDirectory(Path.Combine(_workRoot, "audiobook-no-upgrade-download")).FullName;
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "Novel-Part01.mp3"), "new-part-one");
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "Novel-Part02.mp3"), "new-part-two");
        var root = new RootPersistence(rootPath, scanBooks: true);
        AddLibraryRoot(db, root.Root);
        var bookId = AddWantedEntity(db, EntityKind.Book, "Novel");
        var now = DateTimeOffset.UtcNow;
        var parentId = Guid.NewGuid();
        var childId = Guid.NewGuid();
        db.Acquisitions.AddRange(
            new AcquisitionRow {
                Id = parentId, EntityId = bookId, Kind = EntityKind.Book, BookRendition = BookRendition.Audiobook,
                Status = AcquisitionStatus.Imported, Title = "Novel", Author = "Author", FinalSourcePath = bookFolder,
                AudiobookShape = AudiobookReleaseShape.PartFiles, UpgradeQualityCaptured = true,
                ExternalIdsJson = "{}", SourceUrlsJson = "[]", CreatedAt = now.AddDays(-1), UpdatedAt = now.AddDays(-1)
            },
            new AcquisitionRow {
                Id = childId, EntityId = bookId, Kind = EntityKind.Book, BookRendition = BookRendition.Audiobook,
                Status = AcquisitionStatus.Importing, Title = "Novel", Author = "Author", UpgradeOfAcquisitionId = parentId,
                SelectedReleaseJson = JsonSerializer.Serialize(new SelectedRelease("Author - Novel [M4B]", "Indexer", "release")),
                ExternalIdsJson = "{}", SourceUrlsJson = "[]", CreatedAt = now, UpdatedAt = now
            });
        db.DownloadTransfers.Add(new DownloadTransferRow {
            Id = Guid.NewGuid(), AcquisitionId = childId, ClientItemId = "release", ContentPath = payloadPath,
            Progress = 1, CreatedAt = now, UpdatedAt = now
        });
        await db.SaveChangesAsync();
        var store = AcquisitionTestFactory.Store(db);
        var engine = new BookAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            root,
            new AcquisitionImportPlanner(),
            new ImportFileMover(new TestFileMutationGuard()),
            new FailingMaterializer(),
            Torrents(store),
            new EfAcquisitionHistoryStore(db),
            NullLogger<BookAcquisitionImportEngine>.Instance,
            new EfAcquisitionBlocklistStore(db));
        var import = new AcquisitionImportContext(
            childId, "Novel", "Author", Series: null, Year: null, PosterUrl: null, ExternalIdentity: null, ProfileId: null,
            ContentPath: payloadPath, ClientItemId: null, DownloadClientConfigId: null, Kind: EntityKind.Book,
            EntityId: bookId, BookRendition: BookRendition.Audiobook, UpgradeOfAcquisitionId: parentId);

        await engine.ImportAsync(
            JobContext(db, childId, new MergedImportTestSupport.RecordingJobQueue()), import, CancellationToken.None);

        Assert.Equal(AcquisitionStatus.Failed, await StatusOfAsync(db, childId));
        Assert.Equal("owned-part", await File.ReadAllTextAsync(owned));
        Assert.Single(Directory.GetFiles(bookFolder));
        Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(bookFolder)!, "*.prismedia-new-*"));
        Assert.Contains(
            new SelectedRelease("Author - Novel [M4B]", "Indexer", "release").Identity,
            await new EfAcquisitionBlocklistStore(db).GetIdentitiesAsync(CancellationToken.None));
        Assert.Same(
            AudiobookReleaseShape.PartFiles,
            (await db.Acquisitions.AsNoTracking().SingleAsync(row => row.Id == parentId)).AudiobookShape);
    }

    [Theory]
    [InlineData(true, 7200)]
    [InlineData(false, 7200)]
    [InlineData(true, 0)]
    [InlineData(true, double.NaN)]
    [InlineData(true, 7200, "Film.2020.2160p.WEB-DL", false)]
    [InlineData(true, 7200, "Film.2020.2160p.WEB-DL", true)]
    [InlineData(true, 7200, null, false, false)]
    [InlineData(true, 7200, "Film.2020.2160p.WEB-DL", true, false)]
    public async Task MovieImportProbesBeforeBindingTheDirectPlayableMovie(bool readable, double duration, string? selectedTitle = null,
        bool manualPick = false, bool completeDecode = true) {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "movies")).FullName;
        var payloadPath = Directory.CreateDirectory(Path.Combine(_workRoot, "movie-download")).FullName;
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "Film.2020.mkv"), "video-bytes");
        var root = new RootPersistence(rootPath, scanVideos: true);
        var unrelatedFolder = Directory.CreateDirectory(Path.Combine(rootPath, "Unrelated")).FullName;
        var unrelatedPath = Path.Combine(unrelatedFolder, "Unrelated.mkv");
        await File.WriteAllTextAsync(unrelatedPath, "existing-video");
        var unrelatedId = AddSourceEntity(db, EntityKind.Video, "Unrelated", unrelatedPath);
        var wantedId = await SeedWantedAcquisitionAsync(db, EntityKind.Movie, "Film");
        var store = AcquisitionTestFactory.Store(db);
        var materializer = MovieMaterializer(db, root);
        var engine = new MovieAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            root,
            new DownloadPayloadReader(),
            new ImportFileMover(new TestFileMutationGuard()),
            Torrents(store),
            new EfImportTargetIndex(db),
            new EfAcquisitionBlocklistStore(db),
            new EfAcquisitionHistoryStore(db),
            materializer,
            new MergedImportTestSupport.VideoProbe(readable, duration),
            NullLogger<MovieAcquisitionImportEngine>.Instance,
            new TestVideoPayloadVerifier(completeDecode ? null : "The downloaded video could not be decoded completely."));
        var import = ImportContext(db, EntityKind.Movie, wantedId, "Film", payloadPath, year: 2020);
        if (selectedTitle is not null) {
            (await db.Acquisitions.SingleAsync(row => row.Id == import.Id)).SelectedReleaseJson =
                System.Text.Json.JsonSerializer.Serialize(new SelectedRelease(selectedTitle, null, null, manualPick));
            await db.SaveChangesAsync();
        }
        var queue = new MergedImportTestSupport.RecordingJobQueue();

        await engine.ImportAsync(JobContext(db, import.Id, queue), import, CancellationToken.None);

        var entity = await db.Entities.AsNoTracking().SingleAsync(row => row.Id == wantedId);
        if (!readable || !completeDecode || !double.IsFinite(duration) || duration <= 0 || selectedTitle is not null && !manualPick) {
            Assert.True(entity.IsWanted);
            Assert.False(await HasSourceInSubtreeAsync(db, wantedId));
            Assert.Equal(AcquisitionStatus.ManualImportRequired, (await db.Acquisitions.SingleAsync(row => row.Id == import.Id)).Status);
            Assert.Equal("video-bytes", await File.ReadAllTextAsync(Path.Combine(payloadPath, "Film.2020.mkv")));
            Assert.Empty(queue.Enqueued);
            Assert.Empty(await db.AcquisitionBlocklist.ToArrayAsync());
            return;
        }
        Assert.False(entity.IsWanted);
        Assert.True(await HasSourceInSubtreeAsync(db, wantedId));
        Assert.DoesNotContain(await db.Entities.AsNoTracking().ToArrayAsync(), row =>
            row.ParentEntityId == wantedId && row.KindCode == EntityKind.Video.ToCode());
        Assert.True(await db.Entities.AsNoTracking().AnyAsync(row => row.Id == unrelatedId));
        Assert.DoesNotContain(queue.Enqueued, request => request.Type == JobType.ScanLibrary);
        var importedMovieId = await db.EntityFiles.AsNoTracking()
            .Where(file => file.Role == EntityFileRole.Source && file.Path.EndsWith("Film (2020).mkv"))
            .Select(file => file.EntityId)
            .SingleAsync();
        Assert.Equal(wantedId, importedMovieId);
        Assert.Contains(queue.Enqueued, request =>
            request.Type == JobType.ReconcileEntity && request.TargetEntityId == importedMovieId.ToString());
        Assert.True(await db.ScannedFiles.AsNoTracking().AnyAsync(row =>
            row.LibraryRootId == root.Root.Id
            && row.ScanKind == JobType.ScanLibrary.ToCode()
            && row.Path.EndsWith("Film (2020).mkv", StringComparison.Ordinal)));
        Assert.DoesNotContain(queue.Enqueued, request => request.Type == JobType.ExtractSubtitles);
        Assert.Equal(AcquisitionStatus.Importing, await StatusOfAsync(db, import.Id));
    }

    [Theory]
    [InlineData("Artist - Selected Song.flac")]
    [InlineData("01-artist-selected_song.flac")]
    public async Task StandaloneSongImportPreservesItsRequestedIdentityAndIgnoresOtherTracks(string selectedFilename) {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "single-library")).FullName;
        var payloadPath = Directory.CreateDirectory(Path.Combine(_workRoot, "single-download")).FullName;
        await File.WriteAllTextAsync(Path.Combine(payloadPath, selectedFilename), "selected-audio");
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "Artist - Other Song.flac"), "unrequested-audio");
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "02-artist-selected_song_(instrumental).flac"), "instrumental-audio");
        var root = new RootPersistence(rootPath, scanAudio: true);
        db.LibraryRoots.Add(new LibraryRootRow { Id = root.Root.Id, Path = rootPath, Label = "Music", ScanAudio = true });
        var wantedId = AddWantedEntity(db, EntityKind.AudioTrack, "Selected Song");
        db.EntityExternalIds.Add(new EntityExternalIdRow {
            Id = Guid.NewGuid(), EntityId = wantedId, Provider = ExternalIdProviders.MusicBrainz,
            Value = "selected-recording", CreatedAt = DateTimeOffset.UtcNow
        });
        var id = await AddAcquisitionAsync(db, EntityKind.AudioTrack, wantedId, "Selected Song");
        var store = AcquisitionTestFactory.Store(db);
        var engine = new MusicAcquisitionImportEngine(store, new EfBookAcquisitionProfileStore(db), root,
            new DownloadPayloadReader(), new ImportFileMover(new TestFileMutationGuard()), Torrents(store), new EfImportTargetIndex(db),
            new EfAcquisitionBlocklistStore(db), new EfAcquisitionHistoryStore(db), AlbumMaterializer(db, root),
            NullLogger<MusicAcquisitionImportEngine>.Instance);
        var import = new AcquisitionImportContext(id, "Selected Song", "Artist", "Album", null, null, null,
            null, payloadPath, null, null, Kind: EntityKind.AudioTrack, EntityId: wantedId, TargetLibraryRootId: root.Root.Id);

        var queue = new MergedImportTestSupport.RecordingJobQueue();
        await engine.ImportAsync(JobContext(db, id, queue), import, default);

        var retained = await db.Entities.AsNoTracking().SingleAsync(row => row.Id == wantedId);
        Assert.False(retained.IsWanted, (await db.Acquisitions.SingleAsync(row => row.Id == id)).StatusMessage);
        Assert.Equal("Selected Song", retained.Title);
        Assert.True(await db.EntityExternalIds.AnyAsync(row => row.EntityId == wantedId && row.Value == "selected-recording"));
        Assert.NotNull(retained.ParentEntityId);
        Assert.Equal(EntityKind.AudioLibrary.ToCode(), (await db.Entities.SingleAsync(row => row.Id == retained.ParentEntityId)).KindCode);
        var source = Assert.Single(await db.EntityFiles.Where(row => row.EntityId == wantedId && row.Role == EntityFileRole.Source).ToArrayAsync());
        Assert.Equal("selected-audio", await File.ReadAllTextAsync(source.Path));
        Assert.Single(await db.Entities.Where(row => row.KindCode == EntityKind.AudioTrack.ToCode()).ToArrayAsync());
        Assert.DoesNotContain(queue.Enqueued, job => job.Type == JobType.MonitoredSearch);
    }

    [Fact]
    public async Task ExactSongImportCannotMoveATrackOutOfAnotherAlbum() {
        await using var db = CreateContext();
        var oldAlbum = AddWantedEntity(db, EntityKind.AudioLibrary, "Original album");
        var newAlbum = AddWantedEntity(db, EntityKind.AudioLibrary, "New album");
        var wantedId = AddWantedEntity(db, EntityKind.AudioTrack, "Song", oldAlbum);
        await db.SaveChangesAsync();

        var result = await new AcquisitionHintApplier(db).ReconcileWantedAudioTrackAsync(
            newAlbum, Path.Combine(_workRoot, "Song.flac"), "Song", 0, default, wantedId);

        Assert.Null(result);
        Assert.Equal(oldAlbum, (await db.Entities.SingleAsync(row => row.Id == wantedId)).ParentEntityId);
        Assert.Empty(await db.EntityFiles.Where(row => row.EntityId == wantedId).ToArrayAsync());
    }

    [Fact]
    public async Task PartialAlbumImportReusesArtistPrefixedTrackAndQueuesMissingTrackFallback() {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "music")).FullName;
        var payloadPath = Directory.CreateDirectory(Path.Combine(_workRoot, "album-download")).FullName;
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "04 Pharrell Williams - Happy.flac"), "audio-bytes");
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "99 - Unrequested Deluxe Bonus.flac"), "bonus-bytes");
        var root = new RootPersistence(rootPath, scanAudio: true, autoGenerateMetadata: true);
        AddLibraryRoot(db, root.Root);
        var unrelatedFolder = Directory.CreateDirectory(Path.Combine(rootPath, "Other Artist", "Other Album")).FullName;
        var unrelatedPath = Path.Combine(unrelatedFolder, "01 - Other.flac");
        await File.WriteAllTextAsync(unrelatedPath, "existing-audio");
        var unrelatedId = AddSourceEntity(db, EntityKind.AudioTrack, "Other Track", unrelatedPath);
        var artistId = AddWantedEntity(db, EntityKind.MusicArtist, "Artist");
        var albumId = AddWantedEntity(db, EntityKind.AudioLibrary, "Album", artistId);
        var wantedTrackId = AddWantedEntity(db, EntityKind.AudioTrack, "Happy", albumId);
        var missingTrackId = AddWantedEntity(db, EntityKind.AudioTrack, "Scream", albumId);
        var now = DateTimeOffset.UtcNow;
        db.EntityExternalIds.Add(new EntityExternalIdRow {
            Id = Guid.NewGuid(),
            EntityId = wantedTrackId,
            Provider = ExternalIdProviders.MusicBrainz,
            Value = "recording-identity",
            CreatedAt = now,
            UpdatedAt = now
        });
        var acquisitionId = await AddAcquisitionAsync(db, EntityKind.AudioLibrary, albumId, "Album");
        var store = AcquisitionTestFactory.Store(db);
        var monitorStore = new EfMonitorStore(db);
        await monitorStore.StartAsync(
            acquisitionId,
            EntityKind.AudioLibrary,
            "Album",
            "Artist",
            CancellationToken.None);
        var materializer = AlbumMaterializer(db, root);
        var engine = new MusicAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            root,
            new DownloadPayloadReader(),
            new ImportFileMover(new TestFileMutationGuard()),
            Torrents(store),
            new EfImportTargetIndex(db),
            new EfAcquisitionBlocklistStore(db),
            new EfAcquisitionHistoryStore(db),
            materializer,
            NullLogger<MusicAcquisitionImportEngine>.Instance,
            monitorStore);
        var import = new AcquisitionImportContext(
            acquisitionId,
            "Album",
            Author: "Artist",
            Series: null,
            Year: null,
            PosterUrl: null,
            ExternalIdentity: null,
            ProfileId: null,
            ContentPath: payloadPath,
            ClientItemId: null,
            DownloadClientConfigId: null,
            Kind: EntityKind.AudioLibrary,
            EntityId: albumId,
            TargetLibraryRootId: root.Root.Id);

        var queue = new MergedImportTestSupport.RecordingJobQueue();
        await engine.ImportAsync(JobContext(db, import.Id, queue), import, CancellationToken.None);

        // Structural folders locate the artist/album but do not themselves fulfill a wanted Entity.
        // The imported payload fulfills the concrete track; the album acquisition is completed by
        // its source-backed subtree after the materializer validates it.
        Assert.True((await db.Entities.AsNoTracking().SingleAsync(row => row.Id == artistId)).IsWanted);
        Assert.False((await db.Entities.AsNoTracking().SingleAsync(row => row.Id == albumId)).IsWanted);
        Assert.True(await HasSourceInSubtreeAsync(db, albumId));
        var tracks = await db.Entities.AsNoTracking()
            .Where(row => row.ParentEntityId == albumId && row.KindCode == EntityKind.AudioTrack.ToCode())
            .ToArrayAsync();
        var retainedTrack = Assert.Single(tracks, track => track.Id == wantedTrackId);
        Assert.Equal(wantedTrackId, retainedTrack.Id);
        Assert.Equal("Happy", retainedTrack.Title);
        Assert.False(retainedTrack.IsWanted);
        Assert.True(Assert.Single(tracks, track => track.Id == missingTrackId).IsWanted);
        Assert.True(await HasSourceInSubtreeAsync(db, wantedTrackId));
        Assert.True(await db.EntityExternalIds.AsNoTracking().AnyAsync(row =>
            row.EntityId == wantedTrackId && row.Provider == ExternalIdProviders.MusicBrainz));

        Assert.DoesNotContain(queue.Enqueued, request => request.Type == JobType.ProbeAudio);
        Assert.Contains(queue.Enqueued, request =>
            request.Type == JobType.MonitoredSearch
            && request.Origin == JobGraphOrigin.Background);
        Assert.DoesNotContain(queue.Enqueued, request => request.Type == JobType.ScanAudio);
        var reconciliation = Assert.Single(queue.Enqueued, request => request.Type == JobType.ReconcileEntity);
        Assert.Equal(albumId.ToString(), reconciliation.TargetEntityId);
        Assert.True(await db.Entities.AsNoTracking().AnyAsync(row => row.Id == unrelatedId));
        Assert.False(File.Exists(Path.Combine(rootPath, "Artist", "Album", "99 - Unrequested Deluxe Bonus.flac")));
        var importCheckpoint = await store.GetImportContextAsync(acquisitionId, CancellationToken.None);
        Assert.True(importCheckpoint!.ImportPlacementCheckpoint!.DiscardRemainingPayload);
        Assert.Equal(AcquisitionStatus.Importing, await StatusOfAsync(db, acquisitionId));
    }

    [Fact]
    public async Task FrozenAlbumImportRetainsProviderTrackIdentitiesWithoutChildFallback() {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "frozen-music")).FullName;
        var payloadPath = Directory.CreateDirectory(Path.Combine(_workRoot, "frozen-download")).FullName;
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "01. Frozen Heart.mp3"), "frozen-heart");
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "09. Fixer Upper.mp3"), "fixer-upper");
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "10. Let It Go.mp3"), "let-it-go");
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "15. Heimr Arnadalr.mp3"), "heimr");
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "99. Deluxe Bonus.mp3"), "bonus");
        var root = new RootPersistence(rootPath, scanAudio: true, autoGenerateMetadata: true);
        AddLibraryRoot(db, root.Root);
        var artistId = AddWantedEntity(db, EntityKind.MusicArtist, "Kristen Anderson-Lopez, Robert Lopez, Christophe Beck");
        var albumId = AddWantedEntity(db, EntityKind.AudioLibrary, "Frozen", artistId);
        var frozenHeartId = AddWantedEntity(db, EntityKind.AudioTrack, "Frozen Heart", albumId, sortOrder: 0);
        var fixerUpperId = AddWantedEntity(db, EntityKind.AudioTrack, "Fixer Upper", albumId, sortOrder: 8);
        var demiId = AddWantedEntity(
            db,
            EntityKind.AudioTrack,
            "Let It Go (Demi Lovato version)",
            albumId,
            sortOrder: 9);
        var heimrId = AddWantedEntity(
            db,
            EntityKind.AudioTrack,
            "Heimr Àrnadalr (score)",
            albumId,
            sortOrder: 14);
        var acquisitionId = await AddAcquisitionAsync(db, EntityKind.AudioLibrary, albumId, "Frozen");
        var store = AcquisitionTestFactory.Store(db);
        var monitorStore = new EfMonitorStore(db);
        await monitorStore.StartAsync(
            acquisitionId,
            EntityKind.AudioLibrary,
            "Frozen",
            "Kristen Anderson-Lopez, Robert Lopez, Christophe Beck",
            CancellationToken.None);
        var engine = new MusicAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            root,
            new DownloadPayloadReader(),
            new ImportFileMover(new TestFileMutationGuard()),
            Torrents(store),
            new EfImportTargetIndex(db),
            new EfAcquisitionBlocklistStore(db),
            new EfAcquisitionHistoryStore(db),
            AlbumMaterializer(db, root),
            NullLogger<MusicAcquisitionImportEngine>.Instance,
            monitorStore);
        var import = new AcquisitionImportContext(
            acquisitionId,
            "Frozen",
            Author: "Kristen Anderson-Lopez, Robert Lopez, Christophe Beck",
            Series: null,
            Year: 2013,
            PosterUrl: null,
            ExternalIdentity: null,
            ProfileId: null,
            ContentPath: payloadPath,
            ClientItemId: null,
            DownloadClientConfigId: null,
            Kind: EntityKind.AudioLibrary,
            EntityId: albumId,
            TargetLibraryRootId: root.Root.Id);
        var queue = new MergedImportTestSupport.RecordingJobQueue();

        await engine.ImportAsync(JobContext(db, import.Id, queue), import, CancellationToken.None);

        var tracks = await db.Entities.AsNoTracking()
            .Where(row => row.ParentEntityId == albumId && row.KindCode == EntityKind.AudioTrack.ToCode())
            .ToArrayAsync();
        Assert.Equal(4, tracks.Length);
        Assert.False(Assert.Single(tracks, track => track.Id == frozenHeartId).IsWanted);
        Assert.False(Assert.Single(tracks, track => track.Id == fixerUpperId).IsWanted);
        Assert.False(Assert.Single(tracks, track => track.Id == demiId).IsWanted);
        Assert.False(Assert.Single(tracks, track => track.Id == heimrId).IsWanted);
        Assert.True(await HasSourceInSubtreeAsync(db, frozenHeartId));
        Assert.True(await HasSourceInSubtreeAsync(db, fixerUpperId));
        Assert.True(await HasSourceInSubtreeAsync(db, demiId));
        Assert.True(await HasSourceInSubtreeAsync(db, heimrId));
        Assert.DoesNotContain(queue.Enqueued, request => request.Type == JobType.MonitoredSearch);
        Assert.DoesNotContain(queue.Enqueued, request => request.Type == JobType.ProbeAudio);
        var reconciliation = Assert.Single(queue.Enqueued, request => request.Type == JobType.ReconcileEntity);
        Assert.Equal(albumId.ToString(), reconciliation.TargetEntityId);
        Assert.False(File.Exists(Path.Combine(rootPath, "Kristen Anderson-Lopez, Robert Lopez, Christophe Beck", "Frozen", "99. Deluxe Bonus.mp3")));
    }

    [Fact]
    public async Task AudioTrackImportBindsWantedTrackBeforeImported() {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "track-music")).FullName;
        var payloadPath = Directory.CreateDirectory(Path.Combine(_workRoot, "track-download")).FullName;
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "01 - Had Enough.mp3"), "audio-bytes");
        var root = new RootPersistence(rootPath, scanAudio: true);
        AddLibraryRoot(db, root.Root);
        var artistId = AddWantedEntity(db, EntityKind.MusicArtist, "Divide Music");
        var albumId = AddWantedEntity(db, EntityKind.AudioLibrary, "Had Enough", artistId);
        var trackId = AddWantedEntity(db, EntityKind.AudioTrack, "Had Enough", albumId);
        var acquisitionId = await AddAcquisitionAsync(db, EntityKind.AudioTrack, trackId, "Had Enough");
        var store = AcquisitionTestFactory.Store(db);
        var materializer = AlbumMaterializer(db, root);
        var engine = new MusicAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            root,
            new DownloadPayloadReader(),
            new ImportFileMover(new TestFileMutationGuard()),
            Torrents(store),
            new EfImportTargetIndex(db),
            new EfAcquisitionBlocklistStore(db),
            new EfAcquisitionHistoryStore(db),
            materializer,
            NullLogger<MusicAcquisitionImportEngine>.Instance);
        var import = new AcquisitionImportContext(
            acquisitionId,
            "Had Enough",
            Author: "Divide Music",
            Series: "Had Enough",
            Year: 2025,
            PosterUrl: null,
            ExternalIdentity: null,
            ProfileId: null,
            ContentPath: payloadPath,
            ClientItemId: null,
            DownloadClientConfigId: null,
            Kind: EntityKind.AudioTrack,
            EntityId: trackId,
            TargetLibraryRootId: root.Root.Id);

        await engine.ImportAsync(JobContext(db, import.Id), import, CancellationToken.None);

        // The request targets the track. Its inferred structural containers may also be independently
        // requested later, so their folder provenance and one child payload must not fulfill them.
        Assert.True((await db.Entities.AsNoTracking().SingleAsync(row => row.Id == artistId)).IsWanted);
        Assert.True((await db.Entities.AsNoTracking().SingleAsync(row => row.Id == albumId)).IsWanted);
        var track = await db.Entities.AsNoTracking().SingleAsync(row => row.Id == trackId);
        Assert.False(track.IsWanted);
        Assert.True(await HasSourceInSubtreeAsync(db, trackId));
        Assert.Equal(3, await db.Entities.AsNoTracking().CountAsync());
        Assert.Equal(AcquisitionStatus.Importing, await StatusOfAsync(db, acquisitionId));
    }

    [Fact]
    public async Task AudioRescanRepairsEnrichedFilenameDuplicateOntoProviderBackedWantedTrack() {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "divide-repair")).FullName;
        var artistPath = Directory.CreateDirectory(Path.Combine(rootPath, "Divide Music")).FullName;
        var albumPath = Directory.CreateDirectory(Path.Combine(artistPath, "Set It On Fire")).FullName;
        var root = new RootPersistence(rootPath, scanAudio: true);
        AddLibraryRoot(db, root.Root);
        var artistId = AddSourceEntity(db, EntityKind.MusicArtist, "Divide Music", artistPath);
        var albumId = AddSourceEntity(db, EntityKind.AudioLibrary, "Set It On Fire", albumPath, artistId);
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow {
            EntityId = albumId,
            LibraryRootId = root.Root.Id
        });
        const string wantedTitle = "Set It On Fire (Inspired by \"Demon Slayer: Mugen Train\")";
        const string scannedTitle = "01. Set It On Fire (Inspired by Demon Slayer_ Mugen Train )";
        var wantedTrackId = AddWantedEntity(db, EntityKind.AudioTrack, wantedTitle, albumId);
        var sourcePath = Path.Combine(albumPath, scannedTitle + ".mp3");
        await File.WriteAllTextAsync(sourcePath, "audio-bytes");
        var duplicateId = AddSourceEntity(
            db,
            EntityKind.AudioTrack,
            scannedTitle,
            sourcePath,
            albumId);
        var now = DateTimeOffset.UtcNow;
        var sourceFileId = db.EntityFiles.Local.Single(file =>
            file.EntityId == duplicateId && file.Role == EntityFileRole.Source).Id;
        db.EntityExternalIds.Add(new EntityExternalIdRow {
            Id = Guid.NewGuid(),
            EntityId = wantedTrackId,
            Provider = ExternalIdProviders.MusicBrainz,
            Value = "set-it-on-fire-recording",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.AudioTrackDetails.Add(new AudioTrackDetailRow {
            EntityId = duplicateId,
            EmbeddedArtist = "Divide Music",
            EmbeddedAlbum = "Set It On Fire"
        });
        db.EntityTechnical.Add(new EntityTechnicalRow {
            EntityId = duplicateId,
            DurationSeconds = 206.04,
            BitRate = 320_000,
            SampleRate = 48_000,
            Channels = 2,
            Codec = MediaCodecs.Mp3,
            UpdatedAt = now
        });
        db.EntityFileFingerprints.Add(new EntityFileFingerprintRow {
            Id = Guid.NewGuid(),
            EntityId = duplicateId,
            EntityFileId = sourceFileId,
            Algorithm = FingerprintAlgorithm.Md5,
            Value = "set-it-on-fire-md5",
            CreatedAt = now
        });
        db.EntityFiles.Add(new EntityFileRow {
            Id = Guid.NewGuid(),
            EntityId = duplicateId,
            Role = EntityFileRole.Waveform,
            Path = AssetPathService.AudioWaveformUrl(duplicateId),
            MimeType = "application/json",
            CreatedAt = now,
            UpdatedAt = now
        });
        var oldProbeId = Guid.NewGuid();
        db.JobRuns.Add(new JobRunRow {
            Id = oldProbeId,
            Type = JobType.ProbeAudio,
            Status = JobRunStatus.Queued,
            PayloadJson = "{}",
            Attempts = 0,
            MaxAttempts = 3,
            TargetEntityKind = EntityKind.AudioTrack.ToCode(),
            TargetEntityId = duplicateId.ToString(),
            TargetLabel = scannedTitle,
            AvailableAt = now,
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        var persistence = new LibraryScanPersistenceService(db);
        var scan = new ScanAudioJobHandler(
            NullLogger<ScanAudioJobHandler>.Instance,
            Discovery(),
            root,
            persistence,
            persistence,
            snapshots: new FixedSnapshotStore(sourcePath),
            acquisitionHints: new AcquisitionHintApplier(db));
        var queue = new MergedImportTestSupport.RecordingJobQueue();
        var scanJob = new JobRunSnapshot(
            Guid.NewGuid(),
            JobType.ScanAudio,
            JobRunStatus.Running,
            0,
            null,
            new ScanRootPayload(root.Root.Id).ToJson(),
            EntityKind.AudioLibrary.ToCode(),
            root.Root.Id.ToString(),
            root.Root.Label,
            now,
            now,
            null);
        await scan.HandleAsync(new JobContext(scanJob, queue), CancellationToken.None);

        var retained = await db.Entities.AsNoTracking().SingleAsync(row => row.Id == wantedTrackId);
        Assert.Equal(wantedTitle, retained.Title);
        Assert.False(retained.IsWanted);
        Assert.True(await db.EntityExternalIds.AsNoTracking().AnyAsync(row =>
            row.EntityId == wantedTrackId
            && row.Provider == ExternalIdProviders.MusicBrainz
            && row.Value == "set-it-on-fire-recording"));
        Assert.False(await db.Entities.AsNoTracking().AnyAsync(row => row.Id == duplicateId));
        var source = await db.EntityFiles.AsNoTracking().SingleAsync(file =>
            file.EntityId == wantedTrackId && file.Role == EntityFileRole.Source);
        Assert.Equal(sourceFileId, source.Id);
        Assert.Equal(sourcePath, source.Path);
        Assert.False(await db.EntityFiles.AsNoTracking().AnyAsync(file =>
            file.EntityId == wantedTrackId && file.Role == EntityFileRole.Waveform));
        var technical = await db.EntityTechnical.AsNoTracking().SingleAsync(row => row.EntityId == wantedTrackId);
        Assert.Equal(206.04, technical.DurationSeconds);
        Assert.Equal(MediaCodecs.Mp3, technical.Codec);
        var fingerprint = await db.EntityFileFingerprints.AsNoTracking().SingleAsync(row =>
            row.EntityId == wantedTrackId && row.Algorithm == FingerprintAlgorithm.Md5);
        Assert.Equal(sourceFileId, fingerprint.EntityFileId);
        Assert.Equal("set-it-on-fire-md5", fingerprint.Value);
        var detail = await db.AudioTrackDetails.AsNoTracking().SingleAsync(row => row.EntityId == wantedTrackId);
        Assert.Equal("Divide Music", detail.EmbeddedArtist);
        Assert.Equal("Set It On Fire", detail.EmbeddedAlbum);
        Assert.Single(await db.Entities.AsNoTracking().Where(row =>
            row.ParentEntityId == albumId && row.KindCode == EntityKind.AudioTrack.ToCode()).ToArrayAsync());
        Assert.Contains(queue.Enqueued, request =>
            request.Type == JobType.GenerateAudioWaveform
            && request.TargetEntityId == wantedTrackId.ToString());
        var oldProbe = await db.JobRuns.AsNoTracking().SingleAsync(row => row.Id == oldProbeId);
        Assert.Equal(JobRunStatus.Cancelled, oldProbe.Status);
    }

    [Fact]
    public async Task AudioRescanLeavesFilesystemPunctuationCollisionUnchanged() {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "divide-ambiguous")).FullName;
        var artistPath = Directory.CreateDirectory(Path.Combine(rootPath, "Divide Music")).FullName;
        var albumPath = Directory.CreateDirectory(Path.Combine(artistPath, "Who's Standing Now")).FullName;
        var root = new RootPersistence(rootPath, scanAudio: true);
        AddLibraryRoot(db, root.Root);
        var artistId = AddSourceEntity(db, EntityKind.MusicArtist, "Divide Music", artistPath);
        var albumId = AddSourceEntity(db, EntityKind.AudioLibrary, "Who's Standing Now", albumPath, artistId);
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow {
            EntityId = albumId,
            LibraryRootId = root.Root.Id
        });
        var punctuatedWantedId = AddWantedEntity(db, EntityKind.AudioTrack, "Who's Standing Now?", albumId);
        var plainWantedId = AddWantedEntity(db, EntityKind.AudioTrack, "Who's Standing Now", albumId);
        var sourcePath = Path.Combine(albumPath, "01. Who's Standing Now .mp3");
        await File.WriteAllTextAsync(sourcePath, "audio-bytes");
        var duplicateId = AddSourceEntity(
            db,
            EntityKind.AudioTrack,
            "01. Who's Standing Now ",
            sourcePath,
            albumId);
        await db.SaveChangesAsync();

        var reconciliations = await new AcquisitionHintApplier(db).ReconcileExistingWantedAudioTracksAsync(
            root.Root.Id,
            CancellationToken.None);

        Assert.Empty(reconciliations);
        Assert.True((await db.Entities.AsNoTracking().SingleAsync(row => row.Id == punctuatedWantedId)).IsWanted);
        Assert.True((await db.Entities.AsNoTracking().SingleAsync(row => row.Id == plainWantedId)).IsWanted);
        Assert.True(await db.Entities.AsNoTracking().AnyAsync(row => row.Id == duplicateId));
        Assert.True(await db.EntityFiles.AsNoTracking().AnyAsync(row =>
            row.EntityId == duplicateId && row.Role == EntityFileRole.Source));
    }

    [Theory]
    [InlineData("Let It Go (Demi Lovato version)", "10. Let It Go", 9)]
    [InlineData("Heimr Àrnadalr (score)", "15. Heimr Arnadalr", 14)]
    public async Task AudioImportReconcilesDecoratedProviderTitleByUniqueTrackPosition(
        string wantedTitle,
        string scannedTitle,
        int sortOrder) {
        await using var db = CreateContext();
        var albumId = AddWantedEntity(db, EntityKind.AudioLibrary, "Frozen");
        var wantedTrackId = AddWantedEntity(
            db,
            EntityKind.AudioTrack,
            wantedTitle,
            albumId,
            sortOrder);
        await db.SaveChangesAsync();
        var sourcePath = Path.Combine(_workRoot, scannedTitle + ".mp3");

        var reconciliation = await new AcquisitionHintApplier(db).ReconcileWantedAudioTrackAsync(
            albumId,
            sourcePath,
            scannedTitle,
            sortOrder,
            CancellationToken.None);

        Assert.Equal(wantedTrackId, reconciliation?.EntityId);
        Assert.False((await db.Entities.AsNoTracking().SingleAsync(row => row.Id == wantedTrackId)).IsWanted);
        Assert.True(await db.EntityFiles.AsNoTracking().AnyAsync(row =>
            row.EntityId == wantedTrackId
            && row.Role == EntityFileRole.Source
            && row.Path == sourcePath));
    }

    [Fact]
    public async Task AudioImportDoesNotGuessWhenProviderTrackPositionIsAmbiguous() {
        await using var db = CreateContext();
        var albumId = AddWantedEntity(db, EntityKind.AudioLibrary, "Album");
        var firstId = AddWantedEntity(db, EntityKind.AudioTrack, "First decorated title", albumId, 9);
        var secondId = AddWantedEntity(db, EntityKind.AudioTrack, "Second decorated title", albumId, 9);
        await db.SaveChangesAsync();

        var reconciliation = await new AcquisitionHintApplier(db).ReconcileWantedAudioTrackAsync(
            albumId,
            Path.Combine(_workRoot, "10. Unrelated release title.mp3"),
            "10. Unrelated release title",
            9,
            CancellationToken.None);

        Assert.Null(reconciliation);
        Assert.True((await db.Entities.AsNoTracking().SingleAsync(row => row.Id == firstId)).IsWanted);
        Assert.True((await db.Entities.AsNoTracking().SingleAsync(row => row.Id == secondId)).IsWanted);
    }

    [Fact]
    public async Task AudioRescanDoesNotDiscardFilenameDuplicateWithPlaybackHistory() {
        await using var db = CreateContext();
        var albumId = AddWantedEntity(db, EntityKind.AudioLibrary, "WAR");
        var wantedTrackId = AddWantedEntity(db, EntityKind.AudioTrack, "WAR", albumId);
        var sourcePath = Path.Combine(_workRoot, "01 - WAR.mp3");
        await File.WriteAllTextAsync(sourcePath, "audio-bytes");
        var duplicateId = AddSourceEntity(db, EntityKind.AudioTrack, "01 - WAR", sourcePath, albumId);
        var now = DateTimeOffset.UtcNow;
        db.EntityConsumptionEvents.Add(new EntityConsumptionEventRow {
            Id = Guid.NewGuid(),
            EntityId = duplicateId,
            Kind = ConsumptionEventKind.Completed,
            OccurredAt = now,
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        var reconciliation = await new AcquisitionHintApplier(db).ReconcileWantedAudioTrackAsync(
            albumId,
            sourcePath,
            "01 - WAR",
            0,
            CancellationToken.None);

        Assert.Null(reconciliation);
        Assert.True((await db.Entities.AsNoTracking().SingleAsync(row => row.Id == wantedTrackId)).IsWanted);
        Assert.True(await db.Entities.AsNoTracking().AnyAsync(row => row.Id == duplicateId));
        Assert.True(await db.EntityConsumptionEvents.AsNoTracking().AnyAsync(row => row.EntityId == duplicateId));
    }

    [Fact]
    public async Task AlbumCheckpointIncludesAudioAndCoverWhileReadinessUsesAudioOnly() {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "music-checkpoint")).FullName;
        var payloadPath = Directory.CreateDirectory(Path.Combine(_workRoot, "album-checkpoint-download")).FullName;
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "01 - Track.flac"), "audio-bytes");
        await File.WriteAllTextAsync(Path.Combine(payloadPath, "cover.jpg"), "cover-bytes");
        var root = new RootPersistence(rootPath, scanAudio: true);
        AddLibraryRoot(db, root.Root);
        var albumId = await SeedWantedAcquisitionAsync(db, EntityKind.AudioLibrary, "Album");
        AddWantedEntity(db, EntityKind.AudioTrack, "Track", albumId);
        await db.SaveChangesAsync();
        var store = AcquisitionTestFactory.Store(db);
        var engine = new MusicAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            root,
            new DownloadPayloadReader(),
            new ImportFileMover(new TestFileMutationGuard()),
            Torrents(store),
            new EfImportTargetIndex(db),
            new EfAcquisitionBlocklistStore(db),
            new EfAcquisitionHistoryStore(db),
            new FailingMaterializer(),
            NullLogger<MusicAcquisitionImportEngine>.Instance);
        var import = ImportContext(db, EntityKind.AudioLibrary, albumId, "Album", payloadPath, author: "Artist");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.ImportAsync(JobContext(db, import.Id), import, CancellationToken.None));

        var checkpoint = Assert.IsType<ImportPlacementCheckpoint>(
            (await store.GetImportContextAsync(import.Id, CancellationToken.None))?.ImportPlacementCheckpoint);
        Assert.Equal(2, checkpoint.Units.Count);
        Assert.Single(checkpoint.Units, unit => unit.IsMedia);
        Assert.Single(checkpoint.Units, unit => !unit.IsMedia);
        Assert.All(checkpoint.Units, unit => {
            Assert.Equal(unit.TargetAbsolutePath, unit.FinalPath);
            Assert.True(File.Exists(unit.TargetAbsolutePath));
        });
        Assert.NotEqual(AcquisitionStatus.Imported, await StatusOfAsync(db, import.Id));
    }

    [Fact]
    public async Task MaterializationFailureKeepsExactMoveCheckpointAndRetryFinishesWithoutDuplicate() {
        await using var db = CreateContext();
        var rootPath = Directory.CreateDirectory(Path.Combine(_workRoot, "failed-books")).FullName;
        var payloadPath = Directory.CreateDirectory(Path.Combine(_workRoot, "failed-book-download")).FullName;
        var sourcePath = Path.Combine(payloadPath, "Novel.epub");
        await File.WriteAllTextAsync(sourcePath, "epub-bytes");
        var root = new RootPersistence(rootPath, scanBooks: true);
        var wantedId = await SeedWantedAcquisitionAsync(db, EntityKind.Book, "Novel");
        var store = AcquisitionTestFactory.Store(db);
        var engine = new BookAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            root,
            new SingleBookPlanner(sourcePath),
            new ImportFileMover(new TestFileMutationGuard()),
            new FailingMaterializer(),
            Torrents(store),
            new EfAcquisitionHistoryStore(db),
            NullLogger<BookAcquisitionImportEngine>.Instance);
        var import = ImportContext(db, EntityKind.Book, wantedId, "Novel", payloadPath, author: "Author");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.ImportAsync(JobContext(db, import.Id), import, CancellationToken.None));

        Assert.NotEqual(AcquisitionStatus.Imported, await StatusOfAsync(db, import.Id));
        Assert.False(File.Exists(sourcePath));
        var persisted = Assert.IsType<ImportPlacementCheckpoint>(
            (await store.GetImportContextAsync(import.Id, CancellationToken.None))?.ImportPlacementCheckpoint);
        var placed = Assert.Single(persisted.Units);
        Assert.Equal(placed.TargetAbsolutePath, placed.FinalPath);
        Assert.True(File.Exists(placed.TargetAbsolutePath));

        // The job handler records the thrown attempt as Failed; its next queue job atomically claims
        // this exact plan. Reproduce that boundary, then prove the engine never replans the consumed source.
        await store.SetStatusAsync(import.Id, AcquisitionStatus.Failed, "Synthetic materialization failure.", CancellationToken.None);
        var retryJobId = Guid.NewGuid();
        Assert.True(await store.TryClaimImportPlacementCheckpointAsync(
            import.Id,
            persisted,
            retryJobId,
            CancellationToken.None));
        var claimed = persisted with { ClaimJobId = retryJobId };
        var retryEngine = new BookAcquisitionImportEngine(
            store,
            new EfBookAcquisitionProfileStore(db),
            root,
            new SingleBookPlanner(sourcePath),
            new ImportFileMover(new TestFileMutationGuard()),
            BookMaterializer(db, root),
            Torrents(store),
            new EfAcquisitionHistoryStore(db),
            NullLogger<BookAcquisitionImportEngine>.Instance);

        await retryEngine.ImportAsync(
            JobContext(retryJobId),
            import with { ImportPlacementCheckpoint = claimed },
            CancellationToken.None);

        Assert.Equal(AcquisitionStatus.Importing, await StatusOfAsync(db, import.Id));
        Assert.Single(Directory.GetFiles(rootPath, "*.epub", SearchOption.AllDirectories));
        Assert.NotNull((await store.GetImportContextAsync(import.Id, CancellationToken.None))?.ImportPlacementCheckpoint);
    }

    [Fact]
    public async Task ReadinessRejectsExpectedPathOwnedOutsideLinkedMovieEvenWhenItHasAnotherSource() {
        await using var db = CreateContext();
        var linkedId = AddWantedEntity(db, EntityKind.Movie, "Linked");
        db.Entities.Local.Single(entity => entity.Id == linkedId).IsWanted = false;
        var unrelatedInsidePath = Path.Combine(_workRoot, "linked-other.mkv");
        var expectedOutsidePath = Path.Combine(_workRoot, "outside-owner.mkv");
        await File.WriteAllTextAsync(unrelatedInsidePath, "inside");
        await File.WriteAllTextAsync(expectedOutsidePath, "outside");
        AddSourceFile(db, linkedId, unrelatedInsidePath);
        AddSourceEntity(db, EntityKind.Video, "Outside owner", expectedOutsidePath);
        await db.SaveChangesAsync();

        var readiness = new EfImportedEntityReadinessPersistence(
            db,
            new EfEntityHierarchyReader(db));

        Assert.False(await readiness.IsReadyAsync(
            linkedId,
            [expectedOutsidePath],
            CancellationToken.None));
    }

    [Fact]
    public async Task ReadinessDoesNotMatchCaseDistinctLinuxSourcePath() {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        await using var db = CreateContext();
        var linkedId = AddWantedEntity(db, EntityKind.Movie, "Case-sensitive movie");
        db.Entities.Local.Single(entity => entity.Id == linkedId).IsWanted = false;
        var actualPath = Path.Combine(_workRoot, "case-sensitive.mkv");
        var differentCasePath = Path.Combine(_workRoot, "CASE-SENSITIVE.mkv");
        await File.WriteAllTextAsync(actualPath, "video");
        AddSourceFile(db, linkedId, actualPath);
        await db.SaveChangesAsync();

        var readiness = new EfImportedEntityReadinessPersistence(
            db,
            new EfEntityHierarchyReader(db));

        Assert.False(await readiness.IsReadyAsync(
            linkedId,
            [differentCasePath],
            CancellationToken.None));
    }

    [Fact]
    public async Task ReadinessMatchesCaseVariantWindowsSourcePathAfterDatabaseLookup() {
        if (!OperatingSystem.IsWindows()) {
            return;
        }

        await using var db = CreateContext();
        var linkedId = AddWantedEntity(db, EntityKind.Movie, "Case-insensitive movie");
        db.Entities.Local.Single(entity => entity.Id == linkedId).IsWanted = false;
        var actualPath = Path.Combine(_workRoot, "case-insensitive.mkv");
        var differentCasePath = Path.Combine(_workRoot, "CASE-INSENSITIVE.mkv");
        await File.WriteAllTextAsync(actualPath, "video");
        AddSourceFile(db, linkedId, actualPath);
        await db.SaveChangesAsync();

        var readiness = new EfImportedEntityReadinessPersistence(
            db,
            new EfEntityHierarchyReader(db));

        Assert.True(await readiness.IsReadyAsync(
            linkedId,
            [differentCasePath],
            CancellationToken.None));
    }

    private static IImportedEntityMaterializer BookMaterializer(
        PrismediaDbContext db,
        RootPersistence root) {
        var persistence = new LibraryScanPersistenceService(db);
        var hints = new AcquisitionHintApplier(db);
        var scan = new ScanBookJobHandler(
            NullLogger<ScanBookJobHandler>.Instance,
            Discovery(),
            root,
            persistence,
            persistence,
            acquisitionHints: hints,
            audio: persistence);
        return Materializer(db, new ImportedBookMaterializationPolicy(scan));
    }

    private static void AddLibraryRoot(PrismediaDbContext db, LibraryRootData root) {
        db.LibraryRoots.Add(new LibraryRootRow {
            Id = root.Id,
            Path = root.Path,
            Label = root.Label,
            Enabled = root.Enabled,
            Recursive = root.Recursive,
            ScanVideos = root.ScanVideos,
            ScanImages = root.ScanImages,
            ScanAudio = root.ScanAudio,
            ScanBooks = root.ScanBooks,
            IsNsfw = root.IsNsfw,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
    }

    private static IImportedEntityMaterializer MovieMaterializer(
        PrismediaDbContext db,
        RootPersistence root) {
        var persistence = new LibraryScanPersistenceService(db);
        var hints = new AcquisitionHintApplier(db);
        var scan = new ScanLibraryJobHandler(
            NullLogger<ScanLibraryJobHandler>.Instance,
            Discovery(),
            root,
            persistence,
            persistence,
            acquisitionHints: hints,
            scanGate: new VideoScanConcurrencyGate());
        return Materializer(db, new ImportedMovieMaterializationPolicy(scan), persistence);
    }

    private static IImportedEntityMaterializer AlbumMaterializer(
        PrismediaDbContext db,
        RootPersistence root) {
        var persistence = new LibraryScanPersistenceService(db);
        var hints = new AcquisitionHintApplier(db);
        var scan = new ScanAudioJobHandler(
            NullLogger<ScanAudioJobHandler>.Instance,
            Discovery(),
            root,
            persistence,
            persistence,
            acquisitionHints: hints);
        return Materializer(db, new ImportedAlbumMaterializationPolicy(scan), persistence);
    }

    private static IImportedEntityMaterializer ComicMaterializer(
        PrismediaDbContext db,
        RootPersistence root) {
        var persistence = new LibraryScanPersistenceService(db);
        var scan = new ScanComicJobHandler(
            NullLogger<ScanComicJobHandler>.Instance,
            Discovery(),
            root,
            persistence,
            new RecordingPageManifestStore(),
            persistence,
            acquisitionHints: new AcquisitionHintApplier(db));
        return Materializer(db, new ImportedComicMaterializationPolicy(scan), persistence);
    }

    private static IImportedEntityMaterializer Materializer(
        PrismediaDbContext db,
        IImportedEntityMaterializationPolicy policy,
        IDownstreamNeedsPersistence? reconciliationRoots = null) =>
        new ImportedEntityMaterializer(
            [policy],
            new EfImportedEntityReadinessPersistence(db, new EfEntityHierarchyReader(db)),
            new EfScanSnapshotStore(db),
            reconciliationRoots);

    private static FileDiscoveryAdapter Discovery() => new(new FileDiscoveryService());

    private static DownloadClientCleanupService Torrents(IAcquisitionStore store) => new(
        store,
        new MergedImportTestSupport.ThrowingClientConfigStore(),
        new MergedImportTestSupport.ThrowingClientFactory(),
        NullLogger<DownloadClientCleanupService>.Instance);

    private static async Task<Guid> SeedWantedAcquisitionAsync(
        PrismediaDbContext db,
        EntityKind kind,
        string title) {
        var entityId = AddWantedEntity(db, kind, title);
        await AddAcquisitionAsync(db, kind, entityId, title);
        return entityId;
    }

    private static Guid AddWantedEntity(
        PrismediaDbContext db,
        EntityKind kind,
        string title,
        Guid? parentId = null,
        int? sortOrder = null) {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(new EntityRow {
            Id = id,
            KindCode = kind.ToCode(),
            Title = title,
            ParentEntityId = parentId,
            SortOrder = sortOrder,
            IsWanted = true,
            CreatedAt = now,
            UpdatedAt = now
        });
        return id;
    }

    private static Guid AddSourceEntity(
        PrismediaDbContext db,
        EntityKind kind,
        string title,
        string sourcePath,
        Guid? parentId = null) {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(new EntityRow {
            Id = id,
            KindCode = kind.ToCode(),
            Title = title,
            ParentEntityId = parentId,
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EntityFiles.Add(new EntityFileRow {
            Id = Guid.NewGuid(),
            EntityId = id,
            Role = EntityFileRole.Source,
            Path = sourcePath,
            CreatedAt = now,
            UpdatedAt = now
        });
        return id;
    }

    private static void AddSourceFile(PrismediaDbContext db, Guid entityId, string sourcePath) {
        var now = DateTimeOffset.UtcNow;
        db.EntityFiles.Add(new EntityFileRow {
            Id = Guid.NewGuid(),
            EntityId = entityId,
            Role = EntityFileRole.Source,
            Path = sourcePath,
            CreatedAt = now,
            UpdatedAt = now
        });
    }

    private static async Task<Guid> AddAcquisitionAsync(
        PrismediaDbContext db,
        EntityKind kind,
        Guid entityId,
        string title) {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Acquisitions.Add(new AcquisitionRow {
            Id = id,
            EntityId = entityId,
            Kind = kind,
            Status = AcquisitionStatus.Importing,
            Title = title,
            ExternalIdsJson = "{}",
            SourceUrlsJson = "[]",
            CreatedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static AcquisitionImportContext ImportContext(
        PrismediaDbContext db,
        EntityKind kind,
        Guid entityId,
        string title,
        string payloadPath,
        string? author = null,
        int? year = null,
        string? series = null) {
        var acquisition = db.Acquisitions.Local.Single(row => row.EntityId == entityId);
        return new AcquisitionImportContext(
            acquisition.Id,
            title,
            author,
            Series: series,
            year,
            PosterUrl: null,
            ExternalIdentity: null,
            ProfileId: null,
            ContentPath: payloadPath,
            ClientItemId: null,
            DownloadClientConfigId: null,
            Kind: kind,
            EntityId: entityId,
            TargetLibraryRootId: null);
    }

    private static async Task<bool> HasSourceInSubtreeAsync(PrismediaDbContext db, Guid entityId) {
        var ids = await new EfEntityHierarchyReader(db).ListSubtreeIdsAsync(entityId, CancellationToken.None);
        return await db.EntityFiles.AsNoTracking().AnyAsync(file =>
            ids.Contains(file.EntityId) && file.Role == EntityFileRole.Source);
    }

    private static async Task<AcquisitionStatus> StatusOfAsync(PrismediaDbContext db, Guid acquisitionId) =>
        await db.Acquisitions.AsNoTracking()
            .Where(row => row.Id == acquisitionId)
            .Select(row => row.Status)
            .SingleAsync();

    private static JobContext JobContext(
        PrismediaDbContext db,
        Guid acquisitionId,
        IJobQueueService? queue = null) {
        var now = DateTimeOffset.UtcNow;
        var jobId = Guid.NewGuid();
        var acquisition = db.Acquisitions.Local.Single(row => row.Id == acquisitionId);
        acquisition.ImportClaimJobId = jobId;
        db.SaveChanges();
        return new JobContext(
            new JobRunSnapshot(
                jobId, JobType.AcquisitionImport, JobRunStatus.Running, 0, null, "{}",
                null, null, null, now, now, null),
            queue ?? new MergedImportTestSupport.RecordingJobQueue());
    }

    private static JobContext JobContext(
        Guid jobId,
        IJobQueueService? queue = null,
        Guid? graphId = null) {
        var now = DateTimeOffset.UtcNow;
        return new JobContext(
            new JobRunSnapshot(
                jobId, JobType.AcquisitionImport, JobRunStatus.Running, 0, null, "{}",
                null, null, null, now, now, null, GraphId: graphId),
            queue ?? new MergedImportTestSupport.RecordingJobQueue());
    }

    private static PrismediaDbContext CreateContext() => new(
        new DbContextOptionsBuilder<PrismediaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private sealed class SingleBookPlanner(string sourcePath) : IAcquisitionImportPlanner {
        public Task<ResolvedImportPlan> PlanAsync(
            string contentPath,
            string libraryRootPath,
            BookImportProfile profile,
            ImportTemplateContext context,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ResolvedImportPlan(
                Blocked: false,
                BlockReason: null,
                [new ResolvedImportItem(
                    sourcePath,
                    Path.Combine(
                        libraryRootPath,
                        context.Author ?? "Unknown Author",
                        $"Novel{Path.GetExtension(sourcePath)}"))]));
    }

    private sealed class SingleTargetPlanner(string sourcePath, string targetRelativePath) : IAcquisitionImportPlanner {
        public Task<ResolvedImportPlan> PlanAsync(
            string contentPath,
            string libraryRootPath,
            BookImportProfile profile,
            ImportTemplateContext context,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ResolvedImportPlan(
                Blocked: false,
                BlockReason: null,
                [new ResolvedImportItem(
                    sourcePath,
                    Path.Combine(libraryRootPath, targetRelativePath))]));
    }

    private sealed class MultipleTargetPlanner(string first, string second) : IAcquisitionImportPlanner {
        public Task<ResolvedImportPlan> PlanAsync(
            string contentPath,
            string libraryRootPath,
            BookImportProfile profile,
            ImportTemplateContext context,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ResolvedImportPlan(
                Blocked: false,
                BlockReason: null,
                [
                    new ResolvedImportItem(first, Path.Combine(libraryRootPath, "Witch Hat Atelier", "Chapter 83.cbz")),
                    new ResolvedImportItem(second, Path.Combine(libraryRootPath, "Witch Hat Atelier", "Chapter 84.cbz"))
                ]));
    }

    private sealed class RecordingPageManifestStore : IEntityPageManifestStore {
        public Task<bool> ReplaceAsync(EntityPageManifest manifest, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<bool> RemoveAsync(Guid entityId, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private static void CreateComicArchive(string path) {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using var page = archive.CreateEntry("001.jpg").Open();
        page.Write([0xff, 0xd8, 0xff, 0xd9]);
    }

    private sealed class FailingMaterializer : IImportedEntityMaterializer {
        public Task<ImportedEntityMaterializationResult> MaterializeAsync(
            EntityKind kind,
            JobContext context,
            ImportedEntityMaterializationRequest request,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Synthetic materialization failure.");
    }

    private sealed class RootPersistence : ILibraryScanRootPersistence {
        private readonly bool _autoGenerateMetadata;

        public RootPersistence(
            string path,
            bool scanVideos = false,
            bool scanAudio = false,
            bool scanBooks = false,
            bool autoGenerateMetadata = false,
            bool scanImages = false) {
            _autoGenerateMetadata = autoGenerateMetadata;
            Root = new LibraryRootData(
                Guid.NewGuid(),
                path,
                "Imported media",
                Enabled: true,
                Recursive: true,
                ScanVideos: scanVideos,
                ScanImages: scanImages,
                ScanAudio: scanAudio,
                ScanBooks: scanBooks,
                IsNsfw: false);
        }

        public LibraryRootData Root { get; }

        public Task<LibraryRootData?> GetLibraryRootAsync(Guid rootId, CancellationToken cancellationToken) =>
            Task.FromResult<LibraryRootData?>(rootId == Root.Id ? Root : null);

        public Task<IReadOnlyList<LibraryRootData>> GetEnabledRootsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LibraryRootData>>([Root]);

        public Task<LibrarySettingsData> GetSettingsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new LibrarySettingsData(
                AutoGenerateMetadata: _autoGenerateMetadata,
                AutoGenerateOshash: false,
                AutoGenerateMd5: false,
                AutoGeneratePreview: false,
                GenerateTrickplay: false,
                TrickplayIntervalSeconds: 10,
                PreviewClipDurationSeconds: 10,
                ThumbnailQuality: 80,
                TrickplayQuality: 80));

        public Task<IReadOnlySet<string>> GetExcludedPathsForRootAsync(
            Guid rootId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        public Task UpdateRootLastScannedAsync(Guid rootId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<int> RemoveEntitiesInExcludedPathsAsync(Guid rootId, CancellationToken cancellationToken) => Task.FromResult(0);
        public Task<int> RemoveEntitiesOutsideLibraryRootsAsync(CancellationToken cancellationToken) => Task.FromResult(0);
        public Task<int> RemoveOrphanTagsAsync(CancellationToken cancellationToken) => Task.FromResult(0);
    }

    private sealed class FixedSnapshotStore(string sourcePath) : IScanSnapshotStore {
        public Task ResetApprovalsAsync(Guid rootId, string scanKind, IReadOnlyCollection<string> paths,
            CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetStorageHoldAsync(Guid rootId, string scanKind, IReadOnlyCollection<string> paths,
            CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task ApproveRemovalAsync(Guid rootId, string absolutePath,
            CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> HasStorageHoldAsync(Guid rootId, CancellationToken cancellationToken) => Task.FromResult(false);


        public Task<IReadOnlyList<FileSignature>> LoadAsync(
            Guid rootId,
            string scanKind,
            CancellationToken cancellationToken) {
            var file = new FileInfo(sourcePath);
            return Task.FromResult<IReadOnlyList<FileSignature>>([
                new FileSignature(file.FullName, file.Length, file.LastWriteTimeUtc.Ticks)
            ]);
        }

        public Task ApplyAsync(
            Guid rootId,
            string scanKind,
            ScanDelta delta,
            CancellationToken cancellationToken) => Task.CompletedTask;

        public Task ClearAsync(Guid rootId, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class SuccessfulAudioProbe : IMediaProbe {
        public Task<AudioProbeData?> ProbeAudioAsync(string filePath, CancellationToken cancellationToken) =>
            Task.FromResult<AudioProbeData?>(new AudioProbeData(
                DurationSeconds: 201.5,
                FileSize: 11,
                BitRate: 262_000,
                Codec: MediaCodecs.Opus,
                Container: null,
                SampleRate: 48_000,
                Channels: 2,
                Artist: "Divide Music",
                Album: "Drag Me Under",
                Title: "Drag Me Under",
                TrackNumber: "1"));

        public Task<VideoProbeData?> ProbeVideoAsync(string filePath, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ImageProbeData?> ProbeImageAsync(string filePath, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<SubtitleStreamData>> ProbeSubtitleStreamsAsync(
            string filePath,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
