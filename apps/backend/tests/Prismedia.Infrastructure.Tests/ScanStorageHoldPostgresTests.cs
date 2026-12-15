using Prismedia.Application.Jobs.Scanning;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Jobs;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Exercises the PostgreSQL predicates for replacement, removal approval and guarded clearing.</summary>
[Trait("Category", "PostgreSQL")]
public sealed class ScanStorageHoldPostgresTests {
    [Fact]
    public async Task ApprovalsAreScopedToExactSubtreesAndNeverGrantPermissionForHeldChildrenOrOtherRoots() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var root = Guid.NewGuid();
        var other = Guid.NewGuid();
        var books = JobType.ScanBook.ToCode();
        var comics = JobType.ScanComic.ToCode();
        db.LibraryRoots.AddRange(
            new LibraryRootRow { Id = root, Path = "/example", Label = "Books" },
            new LibraryRootRow { Id = other, Path = "/other", Label = "Secondary" });
        await db.SaveChangesAsync();

        var snapshots = new EfScanSnapshotStore(db);
        var folder = Path.GetFullPath("/example/10%_complete");
        var first = new FileSignature(Path.Combine(folder, "First.pdf"), 512, 100);
        var missing = new FileSignature(Path.Combine(folder, "Lost.pdf"), 256, 150);
        var sibling = new FileSignature(Path.Combine(folder + "-more", "Second.pdf"), 128, 110);
        var wildcard = new FileSignature(Path.GetFullPath("/example/100Xcomplete/Third.pdf"), 128, 110);
        await snapshots.ApplyAsync(root, books, new ScanDelta([first, missing, sibling, wildcard], [], [], 0), default);
        await snapshots.ApplyAsync(root, comics, new ScanDelta([first], [], [], 0), default);
        await snapshots.ApplyAsync(other, books, new ScanDelta([first], [], [], 0), default);
        await snapshots.SetStorageHoldAsync(root, books, [first.Path, missing.Path], default);
        await snapshots.SetStorageHoldAsync(root, books, [missing.Path], default);
        await snapshots.SetStorageHoldAsync(root, books, [missing.Path], default);
        Assert.True(await snapshots.HasStorageHoldAsync(root, default));
        Assert.False(await snapshots.HasStorageHoldAsync(other, default));
        await snapshots.ApproveRemovalAsync(root, folder, default);
        await snapshots.ClearAsync(root, default);
        var rows = await snapshots.LoadAsync(root, books, default);
        Assert.Equal(4, rows.Count);
        Assert.Equal(first.Path, Assert.Single(rows, file => file.RemovalApproved).Path);
        Assert.Equal(missing.Path, Assert.Single(rows, file => file.StorageHold).Path);
        Assert.True(Assert.Single(await snapshots.LoadAsync(root, comics, default)).RemovalApproved);
        Assert.False(Assert.Single(await snapshots.LoadAsync(other, books, default)).RemovalApproved);

        // A scanner that observed the old snapshot cannot place a hold over a later deliberate removal.
        await snapshots.SetStorageHoldAsync(root, books, [first.Path], default);
        Assert.False(await snapshots.HasStorageHoldAsync(root, default));
        var prior = await snapshots.LoadAsync(root, books, default);
        var delta = ScanSnapshotDiff.Compute(prior, [first, missing, sibling, wildcard]);
        Assert.False(delta.HasChanges);
        Assert.Equal(first.Path, Assert.Single(delta.ReturnedApprovedPaths));
        await snapshots.ResetApprovalsAsync(root, books, delta.ReturnedApprovedPaths, default);
        Assert.True(Assert.Single(await snapshots.LoadAsync(root, comics, default)).RemovalApproved);
        Assert.All(await snapshots.LoadAsync(root, books, default), file => Assert.False(file.RemovalApproved));
        await snapshots.SetStorageHoldAsync(root, books, [first.Path], default);
        Assert.True(await snapshots.HasStorageHoldAsync(root, default));
        foreach (var file in prior) await snapshots.ApproveRemovalAsync(root, file.Path, default);
        await snapshots.ClearAsync(root, default);
        Assert.Empty(await snapshots.LoadAsync(root, books, default));
        Assert.Empty(await snapshots.LoadAsync(root, comics, default));
        Assert.Single(await snapshots.LoadAsync(other, books, default));
    }
}
