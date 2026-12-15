using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Files;
using Prismedia.Application.Jobs;
using Prismedia.Application.Jobs.Scanning;
using Prismedia.Contracts.Files;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Jobs;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Tests;

public sealed partial class FilesServiceTests {
    private static readonly string VideoScan = JobType.ScanLibrary.ToCode();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemovingOrRenamingDirectoryNeverApprovesAMissingChildOrSibling(bool rename) {
        await using var db = StorageContext();
        var snapshots = new EfScanSnapshotStore(db);
        var service = CreateService(snapshots);
        var folder = Directory.CreateDirectory(Path.Combine(_tempRoot.FullName, "Films"));
        var first = Path.Combine(folder.FullName, "First.mkv");
        var held = Path.Combine(folder.FullName, "Lost.mkv");
        var sibling = Path.Combine(_tempRoot.FullName, "Films 2", "Other.mkv");
        await File.WriteAllTextAsync(first, "example");
        await snapshots.ApplyAsync(_rootId, VideoScan,
            new ScanDelta([new(first, 1, 1), new(held, 2, 2), new(sibling, 3, 3)], [], [], 0), default);
        await snapshots.SetStorageHoldAsync(_rootId, VideoScan, [held], default);
        Assert.Equal(held, Assert.Single(await snapshots.LoadAsync(_rootId, VideoScan, default), file => file.StorageHold).Path);

        if (rename) await service.RenameAsync(new FileRenameRequest(_rootId, "Films", "Renamed"), false, default);
        else await service.DeleteAsync(new FileDeleteRequest(_rootId, "Films"), false, default);

        var state = (await snapshots.LoadAsync(_rootId, VideoScan, default)).ToDictionary(file => file.Path);
        Assert.True(state[first].RemovalApproved);
        Assert.False(state[held].RemovalApproved);
        Assert.True(state[held].StorageHold);
        Assert.False(state[sibling].RemovalApproved);
        Assert.True(await snapshots.HasStorageHoldAsync(_rootId, default));
    }

    [Fact]
    public async Task MissingSourceAndConflictingMoveLeaveApprovalsAloneThenSuccessfulMoveApprovesOnlyItsSource() {
        await using var db = StorageContext();
        var snapshots = new EfScanSnapshotStore(db);
        var service = CreateService(snapshots);
        var source = Path.Combine(_tempRoot.FullName, "First.mkv");
        var other = Path.Combine(_tempRoot.FullName, "Other.mkv");
        var missing = Path.Combine(_tempRoot.FullName, "Missing.mkv");
        await File.WriteAllTextAsync(source, "first");
        await File.WriteAllTextAsync(other, "other");
        await snapshots.ApplyAsync(_rootId, VideoScan,
            new ScanDelta([new(source, 1, 1), new(other, 2, 2), new(missing, 3, 3)], [], [], 0), default);
        await Assert.ThrowsAsync<FileOperationException>(() =>
            service.DeleteAsync(new FileDeleteRequest(_rootId, "Missing.mkv"), false, default));
        await Assert.ThrowsAsync<FileOperationException>(() =>
            service.DeleteAsync(new FileDeleteRequest(_rootId, "."), false, default));
        await Assert.ThrowsAsync<FileConflictException>(() =>
            service.MoveAsync(new FileMoveRequest(_rootId, "First.mkv", _rootId, "Other.mkv"), false, default));
        Assert.All(await snapshots.LoadAsync(_rootId, VideoScan, default), file => Assert.False(file.RemovalApproved));

        await service.MoveAsync(new FileMoveRequest(_rootId, "First.mkv", _rootId, "Moved.mkv"), false, default);
        Assert.Equal(source, Assert.Single(await snapshots.LoadAsync(_rootId, VideoScan, default), file => file.RemovalApproved).Path);
    }

    [Fact]
    public async Task RetryRequiresAWritableVisibleHeldRootAndOnlyAnExplicitRescanSupersedesProtection() {
        await using var db = StorageContext();
        var snapshots = new EfScanSnapshotStore(db);
        var service = CreateService(snapshots);
        var path = Path.Combine(_tempRoot.FullName, "Missing.mkv");
        await File.WriteAllTextAsync(Path.Combine(_tempRoot.FullName, "Here.mkv"), "other media");
        var root = Persistence.Roots[_rootId];
        await snapshots.ApplyAsync(_rootId, VideoScan, new ScanDelta([new(path, 1, 1)], [], [], 0), default);
        Assert.Equal(0, (await service.RetryStorageScanAsync(_rootId, false, default)).ScansQueued);
        await snapshots.SetStorageHoldAsync(_rootId, VideoScan, [path], default);
        Persistence.Roots[_rootId] = root with { IsNsfw = true };
        await Assert.ThrowsAsync<FileOperationException>(() => service.RetryStorageScanAsync(_rootId, true, default));
        await Assert.ThrowsAsync<FileOperationException>(() => service.RetryStorageScanAsync(Guid.NewGuid(), false, default));
        foreach (var blocked in new[] { root with { Enabled = false }, root with { IsReadOnly = true } }) {
            Persistence.Roots[_rootId] = blocked;
            Assert.Equal(0, (await service.RetryStorageScanAsync(_rootId, false, default)).ScansQueued);
        }
        Assert.Empty(Queue.Enqueued);
        Persistence.Roots[_rootId] = root;
        Assert.Equal(2, (await service.RetryStorageScanAsync(_rootId, false, default)).ScansQueued);
        Assert.Empty(Queue.Cancelled);
        Assert.All(Queue.Enqueued, job => {
            Assert.True(ScanRootPayload.TryParse(job.PayloadJson, out var payload));
            Assert.Equal(new ScanRootPayload(_rootId), payload);
        });
        Assert.True(await snapshots.HasStorageHoldAsync(_rootId, default));
        Queue.Enqueued.Clear();
        await service.RescanAsync(new FileRescanRequest(_rootId, null), false, default);
        Assert.Equal(2, Queue.Cancelled.Count);
        Assert.All(Queue.Enqueued, job => {
            Assert.True(ScanRootPayload.TryParse(job.PayloadJson, out var payload));
            Assert.True(payload.ForceReconcile);
        });
    }

    private static PrismediaDbContext StorageContext() =>
        new(new DbContextOptionsBuilder<PrismediaDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}
