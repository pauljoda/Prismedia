using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Prismedia.Application.Files;
using Prismedia.Application.Jobs;
using Prismedia.Application.Jobs.Handlers.Scan;
using Prismedia.Contracts.Files;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Files;
using Prismedia.Infrastructure.Jobs;
using Prismedia.Infrastructure.Media.Adapters;
using Prismedia.Infrastructure.Media.Persistence;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Queue;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// A populated library whose folder suddenly holds nothing is a lost mount until the user says otherwise.
/// These run the real book scan, snapshot, queue, and Files services against PostgreSQL and real folders.
/// </summary>
[Trait("Category", "PostgreSQL")]
public sealed class EmptyLibraryRootScanPostgresTests : IAsyncLifetime {
    private static readonly string ScanKind = JobType.ScanBook.ToCode();
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("prismedia-empty-root-");
    private readonly Guid _rootId = Guid.NewGuid();
    private PostgresTestDatabase _database = null!;

    private string Root => Path.Combine(_folder.FullName, "library");
    private string Detached => Path.Combine(_folder.FullName, "detached");

    public async Task InitializeAsync() {
        _database = await PostgresTestDatabase.CreateAsync();
        Directory.CreateDirectory(Root);
        await File.WriteAllTextAsync(Path.Combine(Root, "First.pdf"), "first");
        await File.WriteAllTextAsync(Path.Combine(Root, "Second.pdf"), "second");
        await using var db = _database.CreateContext();
        db.LibraryRoots.Add(new LibraryRootRow {
            Id = _rootId,
            Path = Root,
            Label = "Private shelf",
            Enabled = true,
            Recursive = true,
            ScanBooks = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        await ScanAsync(Full);
    }

    public async Task DisposeAsync() {
        if (_database is not null) await _database.DisposeAsync();
        _folder.Delete(recursive: true);
    }

    private ScanRootPayload Full => new(_rootId);
    private ScanRootPayload Changes => new(_rootId, ChangesOnly: true);

    public static TheoryData<string, bool> LostStorageScans => new() {
        { "routine", true }, { "routine", false },
        { "deep", true },
        { "changes", true }, { "changes", false },
        { "all-roots", true }, { "all-roots", false },
    };

    [Theory]
    [MemberData(nameof(LostStorageScans))]
    public async Task LostStorageFailsTheScanAndKeepsEveryIdentityUntilItReturns(string scan, bool leavesEmptyFolder) {
        var books = await BookIdsAsync();
        Assert.Equal(2, books.Length);
        DetachStorage(leavesEmptyFolder);
        if (scan == "changes") await RecordChangesAsync();

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => ScanAsync(scan switch {
            "deep" => Full with { Deep = true },
            "changes" => Changes,
            "all-roots" => null,
            _ => Full
        }));

        Assert.DoesNotContain("Private shelf", failure.Message);
        if (leavesEmptyFolder) Assert.Contains("reconnect it", failure.Message);
        Assert.Equal(books, await BookIdsAsync());
        Assert.Equal(2, await SnapshotCountAsync());

        AttachStorage();
        await ScanAsync(Full);
        Assert.Equal(books, await BookIdsAsync());
        Assert.Equal(2, await SnapshotCountAsync());
    }

    [Fact]
    public async Task WatcherHintsSurviveRetriesButDoNotQueueFailingScansForever() {
        DetachStorage(leavesEmptyFolder: true);
        await RecordChangesAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => ScanAsync(Changes, attempt: 1));
        Assert.True(await HasPendingChangesAsync());

        await Assert.ThrowsAnyAsync<Exception>(() => ScanAsync(Changes, attempt: 3));
        Assert.False(await HasPendingChangesAsync());
        Assert.Equal(2, await SnapshotCountAsync());
    }

    [Fact]
    public async Task DeletingTheLastBookBesideOtherFilesIsAnOrdinaryRemoval() {
        File.Delete(Path.Combine(Root, "First.pdf"));
        File.Delete(Path.Combine(Root, "Second.pdf"));
        await File.WriteAllTextAsync(Path.Combine(Root, "movie.mkv"), "other media");

        await ScanAsync(Full);

        Assert.Empty(await BookIdsAsync());
        Assert.Equal(0, await SnapshotCountAsync());
    }

    [Fact]
    public async Task ExplicitRescanReplacesTheRefusedScanAndAcceptsTheEmptyFolder() {
        DetachStorage(leavesEmptyFolder: true);
        await using (var db = _database.CreateContext()) {
            var queue = new JobQueueService(db);
            await LibraryScanJobs.QueueScansForRootAsync(
                queue, _rootId, "Private shelf", new LibraryScanSelection(false, false, false, Books: true, Comics: true),
                CancellationToken.None);
        }

        await WithFilesAsync(files => files.RescanAsync(
            new FileRescanRequest(_rootId, null), hideNsfw: false, CancellationToken.None));

        await using (var db = _database.CreateContext()) {
            var queued = await db.JobRuns.AsNoTracking()
                .SingleAsync(run => run.Type == JobType.ScanBook && run.Status == JobRunStatus.Queued);
            Assert.True(ScanRootPayload.TryParse(queued.PayloadJson, out var payload));
            await ScanAsync(payload);
        }
        Assert.Empty(await BookIdsAsync());
        Assert.Equal(0, await SnapshotCountAsync());
    }

    [Fact]
    public async Task DeletingEveryFileInPrismediaSettlesTheEmptyLibraryWithoutARescan() {
        await WithFilesAsync(async files => {
            await files.DeleteAsync(new FileDeleteRequest(_rootId, "First.pdf"), false, CancellationToken.None);
            return await files.DeleteAsync(new FileDeleteRequest(_rootId, "Second.pdf"), false, CancellationToken.None);
        });
        Assert.Empty(Directory.EnumerateFileSystemEntries(Root));

        await ScanAsync(Changes);

        Assert.Empty(await BookIdsAsync());
        Assert.False(await HasPendingChangesAsync());
    }

    private void DetachStorage(bool leavesEmptyFolder) {
        Directory.Move(Root, Detached);
        if (leavesEmptyFolder) Directory.CreateDirectory(Root);
    }

    private void AttachStorage() {
        if (Directory.Exists(Root)) Directory.Delete(Root);
        Directory.Move(Detached, Root);
    }

    private async Task ScanAsync(ScanRootPayload? payload, int attempt = 3) {
        await using var db = _database.CreateContext();
        var persistence = new LibraryScanPersistenceService(db);
        var handler = new ScanBookJobHandler(
            NullLogger<ScanBookJobHandler>.Instance,
            new FileDiscoveryAdapter(new FileDiscoveryService()),
            persistence,
            persistence,
            persistence,
            new EfScanSnapshotStore(db),
            audio: persistence,
            changeIntake: new EfLibraryFileChangeIntake(db));
        var job = new JobRunSnapshot(
            Guid.NewGuid(), JobType.ScanBook, JobRunStatus.Running, 0, null, payload?.ToJson() ?? "{}",
            JobTargetKinds.LibraryRoot, _rootId.ToString(), "Private shelf",
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, Attempts: attempt, MaxAttempts: 3);
        await handler.HandleAsync(
            new JobContext(job, new MergedImportTestSupport.RecordingJobQueue()), CancellationToken.None);
    }

    private async Task WithFilesAsync(Func<FilesService, Task<FileOperationResponse>> act) {
        await using var db = _database.CreateContext();
        var hierarchy = new EfEntityHierarchyReader(db);
        await act(new FilesService(
            new EfFilesPersistence(db),
            new LocalManagedFileStorage(new TestFileMutationGuard()),
            new FileArchivePreparationService(),
            new JobQueueService(db),
            new EntitySourcePathMutationCoordinator(
                new EfEntitySourcePathOwnerReader(db), new EfEntityLifecycleMutationLease(db, hierarchy)),
            new EfLibraryFileChangeIntake(db),
            new EfScanSnapshotStore(db)));
    }

    private async Task RecordChangesAsync() {
        await using var db = _database.CreateContext();
        await new EfLibraryFileChangeIntake(db).RecordAsync(
            _rootId, ScanKind, [Path.Combine(Root, "First.pdf"), Path.Combine(Root, "Second.pdf")], CancellationToken.None);
    }

    private async Task<bool> HasPendingChangesAsync() {
        await using var db = _database.CreateContext();
        return await new EfLibraryFileChangeIntake(db).HasPendingAsync(_rootId, ScanKind, CancellationToken.None);
    }

    private async Task<Guid[]> BookIdsAsync() {
        await using var db = _database.CreateContext();
        return await db.Entities.AsNoTracking()
            .Where(entity => entity.KindCode == EntityKind.Book.ToCode())
            .OrderBy(entity => entity.Title).Select(entity => entity.Id).ToArrayAsync();
    }

    private async Task<int> SnapshotCountAsync() {
        await using var db = _database.CreateContext();
        return (await new EfScanSnapshotStore(db).LoadAsync(_rootId, ScanKind, CancellationToken.None)).Count;
    }
}
