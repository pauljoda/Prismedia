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
    Task<MetadataMonitorView> ReadAsync(bool showNsfw, int offset, bool changesOnly, CancellationToken token);
    Task<bool> ConfigureAsync(MetadataMonitorRequest request, CancellationToken token);
    Task<bool> UndoAsync(Guid reviewId, bool showNsfw, CancellationToken token);
    Task<MetadataLease?> ClaimAsync(CancellationToken token);
    Task ReviewAsync(MetadataLease lease, CancellationToken token);
}

/// <summary>Gives scan and Identify jobs priority. Expired leases recover after a worker restart.</summary>
public sealed class MetadataMonitorWorker(IServiceScopeFactory scopes, ILogger<MetadataMonitorWorker> log) : BackgroundService {
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        while (await timer.WaitForNextTickAsync(stoppingToken)) {
            try {
                await using var scope = scopes.CreateAsyncScope();
                var services = scope.ServiceProvider;
                var monitor = services.GetRequiredService<IMetadataMonitor>();
                if (await monitor.ClaimAsync(stoppingToken) is not { } lease) continue;
                var user = await services.GetRequiredService<ISecurityPersistence>().GetUserAsync(lease.UserId, stoppingToken);
                if (user is not { Enabled: true, Role: UserRole.Admin } || lease.IncludeNsfw && !user.AllowNsfw) continue;
                services.GetRequiredService<CurrentUserContextHolder>().Set(user, Guid.Empty);
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                budget.CancelAfter(TimeSpan.FromMinutes(2));
                await monitor.ReviewAsync(lease, budget.Token);
            } catch (Exception ex) when (!stoppingToken.IsCancellationRequested) {
                log.LogWarning("Metadata review interrupted ({ErrorType}). The claim will expire automatically.", ex.GetType().Name);
            }
        }
    }
}
