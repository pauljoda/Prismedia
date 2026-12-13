using Prismedia.Application.Jobs;
using Prismedia.Domain.Entities;

namespace Prismedia.Api.Tests;

/// <summary>Accepts job requests without storing them, for endpoint tests whose action also queues work.</summary>
internal sealed class FakeJobQueue : IJobQueueService {
    public Task<bool> HasPendingAsync(JobType type, string? targetEntityId, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    public Task<JobRunSnapshot> EnqueueAsync(EnqueueJobRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new JobRunSnapshot(
            Guid.NewGuid(),
            request.Type,
            JobRunStatus.Queued,
            0,
            null,
            request.PayloadJson ?? "{}",
            request.TargetEntityKind,
            request.TargetEntityId,
            request.TargetLabel,
            DateTimeOffset.UtcNow,
            null,
            null));

    public Task<JobRunSnapshot> EnqueueAsync(JobType type, CancellationToken cancellationToken) =>
        EnqueueAsync(new EnqueueJobRequest(type), cancellationToken);

    public Task<IReadOnlyList<JobRunSnapshot>> ListAsync(bool hideNsfw, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<int> EnqueueBatchAsync(IReadOnlyList<EnqueueJobRequest> requests, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<int> CancelAsync(JobType? type, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<bool> CancelRunAsync(Guid id, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<int> ClearFailuresAsync(JobType? type, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<JobRunSnapshot?> ClaimNextAsync(string workerId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<int> RecoverStaleRunningAsync(string currentWorkerId, TimeSpan staleAfter, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task UpdateProgressAsync(Guid id, int progress, string? message, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task CompleteAsync(Guid id, string? message, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task FailAsync(Guid id, string message, TimeSpan retryDelay, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<IReadOnlyList<JobQueueCount>> GetQueueCountsAsync(bool hideNsfw, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<int> PruneHistoryAsync(TimeSpan retention, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
