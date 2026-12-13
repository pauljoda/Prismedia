using System.Reflection;
using Prismedia.Application.Acquisition;
using Prismedia.Application.Jobs;
using Prismedia.Contracts.Acquisition;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Tests.Acquisition;

public sealed class AcquisitionUploadServiceTests {
    private const string ClientItemId = "upload:staged";
    private static readonly Guid AcquisitionId = Guid.NewGuid();

    [Fact]
    public async Task DisconnectAfterTheUploadIsRecordedStillQueuesTheImportAndKeepsItsFiles() {
        using var request = new CancellationTokenSource();
        var harness = new Harness { OnRecorded = request.Cancel };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.UploadAsync(request.Token));

        Assert.Equal(JobType.AcquisitionImport, Assert.Single(harness.Queued).Type);
        Assert.Empty(harness.Deleted);
    }

    [Fact]
    public async Task QueueFailureAfterTheUploadIsRecordedKeepsItsFilesForRecovery() {
        var harness = new Harness { QueueFailure = new IOException("The queue is unavailable.") };

        await Assert.ThrowsAsync<IOException>(() => harness.UploadAsync(CancellationToken.None));

        Assert.Empty(harness.Deleted);
    }

    [Fact]
    public async Task RejectedUploadRemovesItsStagedFiles() {
        var harness = new Harness { Accepts = false };

        await Assert.ThrowsAsync<AcquisitionConfigurationException>(() => harness.UploadAsync(CancellationToken.None));

        Assert.Equal(ClientItemId, Assert.Single(harness.Deleted));
        Assert.Empty(harness.Queued);
    }

    [Fact]
    public async Task FailureToRecordTheUploadRemovesItsStagedFiles() {
        var harness = new Harness { OnRecorded = () => throw new IOException("The database is unavailable.") };

        await Assert.ThrowsAsync<IOException>(() => harness.UploadAsync(CancellationToken.None));

        Assert.Equal(ClientItemId, Assert.Single(harness.Deleted));
        Assert.Empty(harness.Queued);
    }

    private sealed class Harness {
        public bool Accepts { get; init; } = true;
        public Action? OnRecorded { get; init; }
        public Exception? QueueFailure { get; init; }
        public List<EnqueueJobRequest> Queued { get; } = [];
        public List<string> Deleted { get; } = [];

        public Task<AcquisitionDetail> UploadAsync(CancellationToken cancellationToken) {
            var state = Proxy<IAcquisitionUploadStore>((method, _) => method switch {
                nameof(IAcquisitionUploadStore.PrepareAsync) => Task.FromResult<Guid?>(AcquisitionId),
                nameof(IAcquisitionUploadStore.CompleteAsync) => RecordAsync(),
                _ => throw new NotSupportedException(method)
            });
            var storage = Proxy<IAcquisitionUploadStorage>((method, args) => method switch {
                nameof(IAcquisitionUploadStorage.StageAsync) =>
                    Task.FromResult(new CompletedAcquisitionUpload(ClientItemId, "/staged/payload", "Book.pdf")),
                nameof(IAcquisitionUploadStorage.DeleteAsync) => DeleteAsync((string)args![0]!),
                _ => throw new NotSupportedException(method)
            });
            var acquisitions = Proxy<IAcquisitionStore>((method, args) => method switch {
                nameof(IAcquisitionStore.GetAsync) => ReadAsync((CancellationToken)args![1]!),
                nameof(IAcquisitionStore.GetUpgradeOwnedQualityAsync) => Task.FromResult<UpgradeOwnedQuality?>(null),
                _ => throw new NotSupportedException(method)
            });
            var queue = Proxy<IJobQueueService>((method, args) => method switch {
                nameof(IJobQueueService.EnqueueAsync) =>
                    EnqueueAsync((EnqueueJobRequest)args![0]!, (CancellationToken)args[1]!),
                _ => throw new NotSupportedException(method)
            });
            var service = new AcquisitionUploadService(
                state, storage, acquisitions, new AcquisitionCompletionService(acquisitions, queue));
            return service.UploadAsync(
                Guid.NewGuid(), [new AcquisitionUploadItem("Book.pdf", Stream.Null)], cancellationToken);
        }

        private async Task<bool> RecordAsync() {
            await Task.Yield();
            OnRecorded?.Invoke();
            return Accepts;
        }

        private Task DeleteAsync(string clientItemId) {
            Deleted.Add(clientItemId);
            return Task.CompletedTask;
        }

        private static async Task<AcquisitionDetail?> ReadAsync(CancellationToken cancellationToken) {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            return new AcquisitionDetail(
                new AcquisitionSummary(
                    AcquisitionId, AcquisitionStatus.Downloaded, null, "Book", null, null, null, null, 1,
                    DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, Kind: EntityKind.Book, BookRendition: BookRendition.Ebook),
                []);
        }

        private async Task<JobRunSnapshot> EnqueueAsync(EnqueueJobRequest request, CancellationToken cancellationToken) {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            if (QueueFailure is not null) throw QueueFailure;
            Queued.Add(request);
            return new JobRunSnapshot(
                Guid.NewGuid(), request.Type, JobRunStatus.Queued, 0, null, request.PayloadJson ?? "{}",
                request.TargetEntityKind, request.TargetEntityId, request.TargetLabel, DateTimeOffset.UtcNow, null, null);
        }
    }

    private static T Proxy<T>(Func<string, object?[]?, object?> call) where T : class {
        var proxy = DispatchProxy.Create<T, Boundary>();
        ((Boundary)(object)proxy).Call = call;
        return proxy;
    }

    public class Boundary : DispatchProxy {
        public Func<string, object?[]?, object?> Call { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Call(targetMethod!.Name, args);
    }
}
