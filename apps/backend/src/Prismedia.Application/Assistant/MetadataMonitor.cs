using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>Single-use permission to examine one item in the approving user's scope.</summary>
public sealed record MetadataLease(Guid Id, Guid UserId, bool IncludeNsfw, MetadataCoverage Coverage);

/// <summary>Durable controls and atomic, missing-only metadata edits.</summary>
public interface IMetadataMonitor {
    Task<MetadataMonitorView> ReadAsync(bool showNsfw, int offset, bool changesOnly, CancellationToken token,
        bool pendingOnly = false, string? search = null);
    /// <summary>Resolve a stored choice without a model call. Commit only when the current preview matches the supplied revision.</summary>
    Task<MetadataPreview?> SelectAsync(Guid reviewId, MetadataSelection selection, bool showNsfw, CancellationToken token);
    /// <summary>Allow the latest unresolved review to be evaluated again using the current worker budget.</summary>
    Task<bool> RecheckAsync(Guid reviewId, bool showNsfw, CancellationToken token);
    /// <summary>Hide or reopen a current choice without editing catalog fields.</summary>
    Task<bool> DismissAsync(Guid reviewId, bool dismissed, bool showNsfw, CancellationToken token);
    Task<bool> ConfigureAsync(MetadataMonitorRequest request, CancellationToken token);
    Task<bool> UndoAsync(Guid reviewId, bool showNsfw, CancellationToken token);
    /// <summary>Bring the next pass forward without clearing budgets, reviews or an active worker lease.</summary>
    Task<bool> CheckNowAsync(bool showNsfw, CancellationToken token);
    Task<MetadataLease?> ClaimAsync(CancellationToken token);
    Task ReviewAsync(MetadataLease lease, CancellationToken token);
}

/// <summary>Gives scan and Identify jobs priority. Expired leases recover after a worker restart.</summary>
public sealed class MetadataMonitorWorker(IServiceScopeFactory scopes, ILogger<MetadataMonitorWorker> log) : BackgroundService {
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        while (await timer.WaitForNextTickAsync(stoppingToken)) {
            try {
                // Claiming resolves the worker's system context. Review in a fresh scope
                // so no system-bound dependency can escape the approving admin's permissions.
                MetadataLease? lease;
                await using (var claim = scopes.CreateAsyncScope()) {
                    lease = await claim.ServiceProvider.GetRequiredService<IMetadataMonitor>().ClaimAsync(stoppingToken);
                }
                if (lease == null) continue;
                await using var scope = scopes.CreateAsyncScope();
                var services = scope.ServiceProvider;
                var user = await services.GetRequiredService<ISecurityPersistence>().GetUserAsync(lease.UserId, stoppingToken);
                if (user is not { Enabled: true, Role: UserRole.Admin } || lease.IncludeNsfw && !user.AllowNsfw) continue;
                services.GetRequiredService<CurrentUserContextHolder>().Set(user, Guid.Empty);
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                budget.CancelAfter(TimeSpan.FromMinutes(2));
                await services.GetRequiredService<IMetadataMonitor>().ReviewAsync(lease, budget.Token);
            } catch (Exception ex) when (!stoppingToken.IsCancellationRequested) {
                log.LogWarning("Metadata review interrupted ({ErrorType}). The claim will expire automatically.", ex.GetType().Name);
            }
        }
    }
}
