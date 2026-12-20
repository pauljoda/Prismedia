using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Application.Security;
using Prismedia.Application.Settings;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Shared by the HTTP gate and both worker processes. Always reads PostgreSQL, never a cached setting snapshot.</summary>
internal sealed class EfAssistantAvailability(PrismediaDbContext db, ICurrentUserContext user) : IAssistantAvailability {
    public async Task<bool> EnabledAsync(CancellationToken token) => !await db.DisabledAi().AnyAsync(token);

    public async Task<AssistantAvailability> ReadAsync(CancellationToken token) {
        var enabled = await EnabledAsync(token);
        if (!enabled || !user.IsAdmin) return new(enabled, false);
        var provider = await (from choice in db.AssistantModelAssignments.AsNoTracking()
            join row in db.AssistantProviders.AsNoTracking() on choice.ProviderId equals row.Id
            where choice.Role == AssistantModelRole.Background && choice.Model != "" && row.Enabled
            select row).SingleOrDefaultAsync(token);
        return new(true, provider != null && EfAssistantProviderStore.Egress(provider).Contains(AssistantEgressCategory.Metadata));
    }
}

internal static class AssistantAccessQuery {
    internal static IQueryable<AppSettingRow> DisabledAi(this PrismediaDbContext db) =>
        db.AppSettings.Where(row => row.Key == AppSettings.Assistant.Enabled.Key && row.ValueJson != "true");
}
