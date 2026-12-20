using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Settings;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Settings;

/// <summary>Uses PostgreSQL JSON equality and the unique setting key to guard a preview against concurrent edits.</summary>
public sealed class EfConditionalSettingWriter(PrismediaDbContext db, SettingsSnapshotCache cache, TimeProvider clock) : IConditionalSettingWriter {
    /// <inheritdoc />
    public async Task<bool> TryReplaceAsync(string key, string? expectedJson, string? replacementJson, CancellationToken cancellationToken) {
        var now = clock.GetUtcNow();
        int affected;
        if (expectedJson is null) {
            if (replacementJson is null) return false;
            affected = await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO app_settings (key, value_json, created_at, updated_at)
                VALUES ({key}, CAST({replacementJson} AS jsonb), {now}, {now})
                ON CONFLICT (key) DO NOTHING
                """, cancellationToken);
        } else {
            var matching = db.AppSettings.Where(row => row.Key == key && row.ValueJson == expectedJson);
            affected = replacementJson is null
                ? await matching.ExecuteDeleteAsync(cancellationToken)
                : await matching.ExecuteUpdateAsync(update => update
                    .SetProperty(row => row.ValueJson, replacementJson)
                    .SetProperty(row => row.UpdatedAt, now), cancellationToken);
        }
        cache.InvalidateOverrides();
        return affected == 1;
    }
}
