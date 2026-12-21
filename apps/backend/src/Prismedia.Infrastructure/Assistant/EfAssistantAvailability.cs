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
        var providers = await (from choice in db.AssistantModelAssignments.AsNoTracking()
            join row in db.AssistantProviders.AsNoTracking() on choice.ProviderId equals row.Id
            where (choice.Role == AssistantModelRole.Background || choice.Role == AssistantModelRole.Chat) && choice.Model != "" && row.Enabled
            where row.Kind != AssistantProviderKind.ChatGpt || row.OwnerUserId == user.UserId
                && (choice.Role == AssistantModelRole.Chat || row.AllowAutomation && db.AssistantAdmins().Any(u => u.Id == user.UserId))
            select new { choice.Role, Provider = row }).ToArrayAsync(token);
        var ready = providers.Any(item => item.Role == AssistantModelRole.Background
            && EfAssistantProviderStore.Egress(item.Provider).Contains(AssistantEgressCategory.Metadata));
        return new(true, ready, providers.Any(item => item.Role == AssistantModelRole.Chat));
    }
}

internal static class AssistantAccessQuery {
    internal static IQueryable<UserRow> AssistantAdmins(this PrismediaDbContext db) =>
        db.Users.Where(user => user.Enabled && user.Role == UserRole.Admin);

    internal static IQueryable<AppSettingRow> DisabledAi(this PrismediaDbContext db) =>
        db.AppSettings.Where(row => row.Key == AppSettings.Assistant.Enabled.Key && row.ValueJson != "true");
}
