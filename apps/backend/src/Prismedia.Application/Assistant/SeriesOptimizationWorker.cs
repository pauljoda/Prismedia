using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Prismedia.Application.Security;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>Claims one series at a time across worker replicas. A crashed pass can be reclaimed after its lease expires.</summary>
public sealed class SeriesOptimizationWorker(IServiceScopeFactory scopes, ILogger<SeriesOptimizationWorker> logger) : BackgroundService {
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        var cleanup = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested) {
            try {
                if (DateTimeOffset.UtcNow >= cleanup) {
                    cleanup = DateTimeOffset.UtcNow.AddHours(1);
                    await using var maintenance = scopes.CreateAsyncScope();
                    await maintenance.ServiceProvider.GetRequiredService<IEpisodeRecovery>().ExpireAsync(stoppingToken);
                }
                await using var scope = scopes.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<ISeriesOptimizationStore>();
                if (await store.ClaimAsync(stoppingToken) is { } claim) {
                    SeriesReviewResult result;
                    try {
                        using var budget = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                        budget.CancelAfter(TimeSpan.FromMinutes(8));
                        result = await WorkAsync(claim, budget.Token);
                    } catch (Exception ex) when (!stoppingToken.IsCancellationRequested) {
                        logger.LogWarning(ex, "Series review interrupted for {SeriesId}", claim.SeriesId);
                        result = new("Review interrupted. Check Downloads and provider settings. Will retry tomorrow.");
                    }
                    await store.FinishAsync(claim, result, stoppingToken);
                    continue;
                }
            } catch (Exception ex) when (!stoppingToken.IsCancellationRequested) {
                logger.LogWarning(ex, "Could not process scheduled episode reviews");
            }
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }

    private async Task<SeriesReviewResult> WorkAsync(SeriesReviewClaim claim, CancellationToken token) {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var user = await services.GetRequiredService<ISecurityPersistence>().GetUserAsync(claim.UserId, token);
        if (user is not { Enabled: true, Role: UserRole.Admin }) return new("The approving administrator is no longer active.");
        services.GetRequiredService<CurrentUserContextHolder>().Set(user, Guid.Empty);
        if (!(await services.GetRequiredService<IAssistantAvailability>().ReadAsync(token)).UpgradeReady)
            return new("AI Upgrade is waiting for a background model with metadata access.");
        return await services.GetRequiredService<OptimizeEpisodesSkill>().RunAsync(claim with { HideNsfw = claim.HideNsfw || !user.AllowNsfw }, token);
    }
}
