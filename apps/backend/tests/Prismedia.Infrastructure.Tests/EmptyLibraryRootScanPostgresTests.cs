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
    private string Branch => Path.Combine(Root, "Private author");
    private string[] BranchPaths => [Path.Combine(Branch, "Amber.pdf"), Path.Combine(Branch, "Cobalt.pdf")];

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
        { "deep", true }, { "deep", false },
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

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => ScanAsync(PayloadFor(scan)));

        Assert.DoesNotContain("Private shelf", failure.Message);
        if (leavesEmptyFolder) Assert.Contains("reconnect it", failure.Message);
        Assert.Equal(books, await BookIdsAsync());
        Assert.Equal(2, await SnapshotCountAsync());

        AttachStorage();
        await ScanAsync(Full);
        Assert.Equal(books, await BookIdsAsync());
        Assert.Equal(2, await SnapshotCountAsync());
    }

    private ScanRootPayload? PayloadFor(string scan) => scan switch {
        "deep" => Full with { Deep = true },
        "changes" => Changes,
        "all-roots" => null,
        _ => Full
    };

    [Theory]
    [MemberData(nameof(LostStorageScans))]
    public Task LostBranchPreservesBooksAndPersonalStateUntilAnOrdinaryScanFindsItAgain(
        string scan, bool leavesEmptyFolder) =>
        VerifyBranchRecoveryAsync(PayloadFor(scan), leavesEmptyFolder);

    [Fact]
    public Task AKeepMarkerAloneDoesNotAuthorizeRemovalOfTheBranch() =>
        VerifyBranchRecoveryAsync(Full, leavesEmptyFolder: true, marker: true);

    private async Task VerifyBranchRecoveryAsync(ScanRootPayload? payload, bool leavesEmptyFolder, bool marker = false) {
        var siblings = await BookIdsAsync();
        await AddBranchAsync();
        var books = await BookIdsAsync();
        var branchBooks = books.Except(siblings).ToArray();
        Assert.Equal(2, branchBooks.Length);
        await SeedReadingStateAsync(branchBooks);

        Directory.Move(Branch, Detached);
        if (leavesEmptyFolder) Directory.CreateDirectory(Branch);
        if (marker) await File.WriteAllTextAsync(Path.Combine(Branch, ".keep"), string.Empty);
        // A watcher may deliver only one disappearance before the batch runs.
        if (payload?.ChangesOnly == true) await RecordChangesAsync(BranchPaths[0]);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => ScanAsync(payload));
        Assert.DoesNotContain("Private shelf", failure.Message);
        Assert.DoesNotContain(Root, failure.Message);
        Assert.DoesNotContain(Path.GetFileName(Branch), failure.Message);
        foreach (var path in BranchPaths) Assert.DoesNotContain(Path.GetFileNameWithoutExtension(path), failure.Message);
        Assert.Equal(books, await BookIdsAsync());
        await AssertReadingStateAsync(branchBooks);
        Assert.Equal(4, await SnapshotCountAsync());
        Assert.Equal(BranchPaths, await HeldBookPathsAsync());
        var issue = Assert.Single(await StorageIssuesAsync());
        Assert.Equal(_rootId, issue.LibraryRootId);
        Assert.True(issue.Partial);
        Assert.False(issue.Empty);
        Assert.Equal(2, issue.AffectedFiles);

        // The signatures are identical on return. The normal unchanged fast path must still lift the hold.
        if (leavesEmptyFolder) Directory.Delete(Branch, recursive: true);
        Directory.Move(Detached, Branch);
        await ScanAsync(Full);

        Assert.Equal(books, await BookIdsAsync());
        await AssertReadingStateAsync(branchBooks);
        Assert.Equal(4, await SnapshotCountAsync());
        Assert.Empty(await HeldBookPathsAsync());
        Assert.Empty(await StorageIssuesAsync());
    }

    [Fact]
    public async Task RestoringOneBookKeepsTheOtherOnHoldUntilItReturns() {
        await AddBranchAsync();
        var books = await BookIdsAsync();
        Directory.Move(Branch, Detached);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ScanAsync(Full));

        Directory.CreateDirectory(Branch);
        var paths = BranchPaths;
        File.Move(Path.Combine(Detached, Path.GetFileName(paths[0])), paths[0]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ScanAsync(Full));
        Assert.Equal(paths[1], Assert.Single(await HeldBookPathsAsync()));
        Assert.Equal(1, Assert.Single(await StorageIssuesAsync()).AffectedFiles);
        Assert.Equal(books, await BookIdsAsync());

        File.Move(Path.Combine(Detached, Path.GetFileName(paths[1])), paths[1]);
        await ScanAsync(Full);
        Assert.Equal(books, await BookIdsAsync());
        Assert.Empty(await HeldBookPathsAsync());
        Assert.Empty(await StorageIssuesAsync());
    }

    [Fact]
    public async Task PartialStorageCountExcludesHealthySiblingsAndCountsAPathAcrossScanKindsOnce() {
        await AddBranchAsync();
        Directory.Move(Branch, Detached);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ScanAsync(Full));
        await using var db = _database.CreateContext();
        db.ScannedFiles.Add(new ScannedFileRow {
            LibraryRootId = _rootId, ScanKind = JobType.ScanComic.ToCode(),
            Path = BranchPaths[0], StorageHold = true, UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var issue = Assert.Single(await StorageIssuesAsync());
        Assert.True(issue.Partial);
        Assert.Equal(2, issue.AffectedFiles);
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
            await LibraryScanJobs.QueueScansForRootAsync(
                new JobQueueService(db), _rootId, "Private shelf",
                new LibraryScanSelection(false, false, false, Books: true, Comics: true), CancellationToken.None);
        }
        await ReplaceQueuedScanWithExplicitRescanAsync();
        Assert.Empty(await BookIdsAsync());
        Assert.Equal(0, await SnapshotCountAsync());
    }

    [Fact]
    public async Task ExplicitRescanAcceptsTheMissingBranchAndRetainsHealthySiblings() {
        var siblings = await BookIdsAsync();
        await AddBranchAsync();
        Directory.Move(Branch, Detached);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ScanAsync(Full));
        Assert.Equal(BranchPaths, await HeldBookPathsAsync());

        await WithFilesAsync(files => files.RetryStorageScanAsync(_rootId, false, CancellationToken.None));
        await ReplaceQueuedScanWithExplicitRescanAsync();

        Assert.Equal(siblings, await BookIdsAsync());
        Assert.Equal(2, await SnapshotCountAsync());
        Assert.Empty(await HeldBookPathsAsync());
        Assert.Empty(await StorageIssuesAsync());
    }

    private async Task ReplaceQueuedScanWithExplicitRescanAsync() {
        await using (var db = _database.CreateContext()) {
            var ordinary = await db.JobRuns.AsNoTracking()
                .SingleAsync(run => run.Type == JobType.ScanBook && run.Status == JobRunStatus.Queued);
            Assert.True(ScanRootPayload.TryParse(ordinary.PayloadJson, out var payload));
            Assert.False(payload.ForceReconcile);
        }

        await WithFilesAsync(files => files.RescanAsync(
            new FileRescanRequest(_rootId, null), hideNsfw: false, CancellationToken.None));

        await using (var db = _database.CreateContext()) {
            var queued = await db.JobRuns.AsNoTracking()
                .SingleAsync(run => run.Type == JobType.ScanBook && run.Status == JobRunStatus.Queued);
            Assert.True(ScanRootPayload.TryParse(queued.PayloadJson, out var payload));
            Assert.Equal(_rootId, payload.RootId);
            Assert.True(payload.ForceReconcile);
            await ScanAsync(payload);
        }
    }

    [Fact]
    public async Task DeletingTheBranchBooksInFilesAllowsCleanupAndKeepsSiblings() {
        var siblings = await BookIdsAsync();
        await AddBranchAsync();
        foreach (var path in BranchPaths) {
            await WithFilesAsync(files => files.DeleteAsync(
                new FileDeleteRequest(_rootId, Path.GetRelativePath(Root, path)), false, CancellationToken.None));
        }
        Assert.Empty(Directory.EnumerateFileSystemEntries(Branch));

        await ScanAsync(Changes);

        Assert.Equal(siblings, await BookIdsAsync());
        Assert.Equal(2, await SnapshotCountAsync());
        Assert.Empty(await StorageIssuesAsync());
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

    private async Task AddBranchAsync() {
        Directory.CreateDirectory(Branch);
        foreach (var path in BranchPaths) await File.WriteAllTextAsync(path, Path.GetFileName(path));
        await ScanAsync(Full);
        Assert.Equal(4, (await BookIdsAsync()).Length);
    }

    private async Task SeedReadingStateAsync(Guid[] books) {
        await using var db = _database.CreateContext();
        db.Users.Add(new UserRow {
            Id = TestUserContext.UserId, Username = "reader", NormalizedUsername = "reader",
            DisplayName = "Reader", Role = UserRole.Admin
        });
        for (var i = 0; i < books.Length; i++) {
            db.UserEntityStates.Add(new UserEntityStateRow {
                UserId = TestUserContext.UserId, EntityId = books[i], IsFavorite = true, RatingValue = 4 + i,
                ProgressUnit = ProgressUnit.Page.ToCode(), ProgressIndex = 17 + i, ProgressTotal = 92,
                ProgressUpdatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
            });
        }
        await db.SaveChangesAsync();
    }

    private async Task AssertReadingStateAsync(Guid[] books) {
        await using var db = _database.CreateContext();
        var states = await db.UserEntityStates.AsNoTracking().Where(row => row.UserId == TestUserContext.UserId)
            .ToDictionaryAsync(row => row.EntityId);
        for (var i = 0; i < books.Length; i++) {
            var state = states[books[i]];
            Assert.True(state.IsFavorite);
            Assert.Equal(4 + i, state.RatingValue);
            Assert.Equal(ProgressUnit.Page.ToCode(), state.ProgressUnit);
            Assert.Equal(17 + i, state.ProgressIndex);
            Assert.Equal(92, state.ProgressTotal);
        }
    }

    private async Task<string[]> HeldBookPathsAsync() {
        await using var db = _database.CreateContext();
        return await db.ScannedFiles.AsNoTracking()
            .Where(row => row.LibraryRootId == _rootId && row.ScanKind == ScanKind && row.StorageHold)
            .OrderBy(row => row.Path).Select(row => row.Path).ToArrayAsync();
    }

    private async Task<IReadOnlyList<AttentionStorageIssue>> StorageIssuesAsync() {
        await using var db = _database.CreateContext();
        return await new EfAttentionStorageReader(db, TestUserContext.Admin()).ListAsync(false, CancellationToken.None);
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

    private async Task RecordChangesAsync(params string[] paths) {
        await using var db = _database.CreateContext();
        if (paths.Length == 0) paths = [Path.Combine(Root, "First.pdf"), Path.Combine(Root, "Second.pdf")];
        await new EfLibraryFileChangeIntake(db).RecordAsync(
            _rootId, ScanKind, paths, CancellationToken.None);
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
