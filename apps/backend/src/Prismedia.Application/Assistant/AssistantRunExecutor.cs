using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Prismedia.Application.Security;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>
/// Executes one claimed run inside a fresh scope that acts for the run's user, never as the
/// unrestricted worker system context. Account status, library grants and adult-content limits
/// are re-read at execution time, so a revoked grant takes effect on the next run.
/// </summary>
public sealed class AssistantRunExecutor(
    CurrentUserContextHolder identity,
    ISecurityPersistence security,
    IAssistantRunStore runs,
    IServiceProvider services,
    IServiceScopeFactory scopes,
    ILogger<AssistantRunExecutor> logger) {
    private static readonly TimeSpan CancelPollInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Runs <paramref name="run"/>. Must be the first thing resolved in its scope so no service
    /// captures a system identity first.
    /// </summary>
    public async Task ExecuteAsync(AssistantRunSnapshot run, CancellationToken stoppingToken) {
        var user = await security.GetUserAsync(run.UserId, stoppingToken);
        if (user is null || !user.Enabled) {
            await runs.SetStatusAsync(run.RunId, AssistantRunStatus.Failed, "The account that started this run is no longer active.", stoppingToken);
            return;
        }
        // A queued or paused private run can include earlier replies and checkpointed tool results.
        if (!run.HideNsfw && !user.AllowNsfw) {
            await runs.SetStatusAsync(run.RunId, AssistantRunStatus.Failed, "This conversation is no longer available to this account.", stoppingToken);
            return;
        }
        identity.Set(user, Guid.Empty);
        var authority = new AssistantRunAuthority(run.Autonomy, user.Role == UserRole.Admin,
            user.Role == UserRole.Admin || user.CanRequestContent);

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var watcher = WatchForCancelAsync(scopes, run.RunId, CancelPollInterval, cancellation, logger, cancellation.Token);
        try {
            await services.GetRequiredService<AssistantAgentLoop>().ExecuteAsync(run, authority, cancellation.Token);
        } finally {
            await cancellation.CancelAsync();
            await watcher;
            // The run's access to the app ends with the run.
            try {
                await services.GetRequiredService<IAssistantAppGateway>().ReleaseAsync(CancellationToken.None);
            } catch (Exception exception) {
                logger.LogWarning(exception, "Could not end assistant run {RunId}'s app access.", run.RunId);
            }
        }
    }

    /// <summary>
    /// Cancels a run once its person asks. Each check uses its own scope: the run's tools use the run's
    /// database connection at the same time, and one connection cannot serve both.
    /// </summary>
    internal static async Task WatchForCancelAsync(
        IServiceScopeFactory scopes, Guid runId, TimeSpan interval, CancellationTokenSource cancellation, ILogger logger, CancellationToken token) {
        while (!token.IsCancellationRequested) {
            try {
                await Task.Delay(interval, token);
                await using var scope = scopes.CreateAsyncScope();
                if (!await scope.ServiceProvider.GetRequiredService<IAssistantRunStore>().IsCancelRequestedAsync(runId, token)) continue;
                logger.LogInformation("Assistant run {RunId} was cancelled.", runId);
                await cancellation.CancelAsync();
                return;
            } catch (OperationCanceledException) {
                // The run finished or the worker is stopping.
                return;
            } catch (Exception exception) {
                // A missed check must not end a run that is still working. The next one follows shortly.
                logger.LogWarning(exception, "Could not check whether assistant run {RunId} was cancelled.", runId);
            }
        }
    }
}

/// <summary>
/// Hosts assistant runs in the worker. It claims queued runs as soon as the API signals them,
/// runs a small number at once, heartbeats while they execute, and fails runs left behind by a
/// worker that stopped.
/// </summary>
public sealed class AssistantRunWorker(
    IServiceScopeFactory scopes,
    IAssistantRunSignal signal,
    ILogger<AssistantRunWorker> logger) : BackgroundService {
    private const int Concurrency = 2;
    private static readonly TimeSpan IdleWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan HeartbeatTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(30);
    private readonly string _workerId = $"{Environment.MachineName}:{Environment.ProcessId}";

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        var nextRecovery = DateTimeOffset.MinValue;
        var running = new HashSet<Task>();
        while (!stoppingToken.IsCancellationRequested) {
            if (DateTimeOffset.UtcNow >= nextRecovery) {
                await RecoverAsync(stoppingToken);
                nextRecovery = DateTimeOffset.UtcNow.Add(HeartbeatInterval);
            }
            running.RemoveWhere(task => task.IsCompleted);
            if (running.Count >= Concurrency) {
                await Task.WhenAny(running.Append(Task.Delay(IdleWait, stoppingToken)));
                continue;
            }
            AssistantRunSnapshot? claimed = null;
            try {
                await using var scope = scopes.CreateAsyncScope();
                claimed = await scope.ServiceProvider.GetRequiredService<IAssistantRunStore>().ClaimNextAsync(_workerId, stoppingToken);
            } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
                break;
            } catch (Exception exception) {
                logger.LogError(exception, "Could not claim an assistant run.");
            }
            if (claimed is null) {
                try { await signal.WaitForQueuedAsync(IdleWait, stoppingToken); } catch (OperationCanceledException) { break; }
                continue;
            }
            running.Add(RunAsync(claimed, stoppingToken));
        }
        await Task.WhenAll(running);
    }

    private async Task RecoverAsync(CancellationToken stoppingToken) {
        try {
            await using var scope = scopes.CreateAsyncScope();
            var failed = await scope.ServiceProvider.GetRequiredService<IAssistantRunStore>().FailAbandonedAsync(HeartbeatTimeout, stoppingToken);
            if (failed > 0) logger.LogWarning("Marked {Count} interrupted assistant runs as failed.", failed);
        } catch (Exception exception) when (exception is not OperationCanceledException) {
            logger.LogError(exception, "Could not recover interrupted assistant runs.");
        }
    }

    private async Task RunAsync(AssistantRunSnapshot run, CancellationToken stoppingToken) {
        using var heartbeat = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var beating = HeartbeatAsync(run.RunId, heartbeat.Token);
        try {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AssistantRunExecutor>().ExecuteAsync(run, stoppingToken);
        } catch (Exception exception) when (exception is not OperationCanceledException) {
            logger.LogError(exception, "Assistant run {RunId} crashed.", run.RunId);
            await FailCrashedAsync(run.RunId);
        } finally {
            await heartbeat.CancelAsync();
            await beating;
        }
    }

    /// <summary>Ends a crashed run at once, unless it had already finished, so its reply does not wait for the recovery check.</summary>
    private async Task FailCrashedAsync(Guid runId) {
        try {
            await using var scope = scopes.CreateAsyncScope();
            var runs = scope.ServiceProvider.GetRequiredService<IAssistantRunStore>();
            if (await runs.GetStateAsync(runId, CancellationToken.None) is not { Status: AssistantRunStatus.Running or AssistantRunStatus.Pausing }) return;
            await runs.RecordStatusAsync(runId, AssistantRunStatus.Failed, "Something went wrong while answering. Try again.", CancellationToken.None);
            await signal.NotifyChangedAsync(runId, CancellationToken.None);
        } catch (Exception exception) {
            logger.LogError(exception, "Could not mark assistant run {RunId} as failed.", runId);
        }
    }

    private async Task HeartbeatAsync(Guid runId, CancellationToken token) {
        try {
            while (true) {
                await Task.Delay(HeartbeatInterval, token);
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IAssistantRunStore>().HeartbeatAsync(runId, token);
            }
        } catch (OperationCanceledException) {
            // Run finished.
        } catch (Exception exception) {
            logger.LogWarning(exception, "Assistant run {RunId} heartbeat failed.", runId);
        }
    }
}
