using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Requests;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

internal sealed partial class EfContentFinder {
    private DbSet<ContentScopeRow> Scopes => db.Set<ContentScopeRow>();
    private static readonly string[] Supported = RequestKindRegistry.All.Select(d => d.WantedEntityKind.ToCode()).Distinct().ToArray();

    // Nearest explicit choice wins. Hidden or broken ancestry must not authorize a scoped pass.
    private async Task<bool> InScopeAsync(Guid id, CancellationToken token) {
        bool? enabled = null;
        for (var depth = 0; depth < 10; depth++) {
            var item = await Visible.Where(e => e.Id == id).Select(e => new {
                e.ParentEntityId, Rule = Scopes.Where(r => r.EntityId == e.Id).Select(r => (bool?)r.Enabled).FirstOrDefault()
            }).SingleOrDefaultAsync(token);
            if (item == null) return false;
            enabled ??= item.Rule;
            if (enabled == false) return false;
            if (item.ParentEntityId is not Guid parent) return true;
            id = parent;
        }
        return false;
    }

    public async Task<ContentScopeView?> ScopeAsync(Guid id, CancellationToken token) {
        if (!user.IsAdmin || !await availability.EnabledAsync(token)) return null;
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var kind = await Visible.Where(e => e.Id == id && Supported.Contains(e.KindCode)).Select(e => e.KindCode).SingleOrDefaultAsync(token);
        if (kind == null) return null;
        var local = await Scopes.Where(r => r.EntityId == id).Select(r => (bool?)r.Enabled).SingleOrDefaultAsync(token);
        var enabled = await Settings.AnyAsync(c => c.Enabled, token);
        var finding = await Checks.Where(c => c.EntityId == id).Select(c => c.Finding).SingleOrDefaultAsync(token);
        var missing = await MissingAsync(id, token);
        return new(enabled, local, await InScopeAsync(id, token), missing.Count, finding);
    }

    private async Task<List<Guid>> MissingAsync(Guid id, CancellationToken token) {
        // Preview the explicit enable action. Never let a parent reset a more specific pause.
        var eligible = new HashSet<Guid> { id };
        var frontier = new[] { id };
        for (var depth = 1; depth < 10 && frontier.Length > 0; depth++) {
            var next = await Visible.Where(e => e.ParentEntityId.HasValue && frontier.Contains(e.ParentEntityId.Value)
                    && !Scopes.Any(r => r.EntityId == e.Id && !r.Enabled)
                    && !db.Monitors.Any(m => m.EntityId == e.Id && (m.Status != MonitorStatus.Active || m.UpgradeChildAcquisitionId != null)))
                .Select(e => e.Id).ToArrayAsync(token);
            frontier = next.Where(eligible.Add).ToArray();
        }
        var targets = eligible.ToArray();
        return await Retryable(targets).Select(m => m.Id).ToListAsync(token);
    }

    private IQueryable<MonitorRow> Retryable(Guid[]? targets) =>
        from m in db.Monitors
            join e in Visible on m.EntityId equals e.Id
            join a in db.Acquisitions on m.AcquisitionId equals a.Id
            where (targets == null || targets.Contains(e.Id))
                && m.Status == MonitorStatus.Active && m.UpgradeChildAcquisitionId == null && e.IsWanted && a.EntityId == e.Id
                && (a.Status == AcquisitionStatus.AwaitingSelection || a.Status == AcquisitionStatus.Failed)
                && !a.ImportManualReview && a.FinalSourcePath == null && a.RecoveryOfAcquisitionId == null
                && a.UpgradeOfAcquisitionId == null && a.TeardownIntent == null
                && !db.AcquisitionImportHints.Any(h => h.AcquisitionId == a.Id && !h.Consumed)
                && !db.EntityFiles.Any(f => f.EntityId == e.Id && f.Role == EntityFileRole.Source)
                && !db.ReleaseCandidates.Any(r => r.AcquisitionId == a.Id && r.Accepted)
                && !db.DownloadTransfers.Any(t => t.AcquisitionId == a.Id)
                && !db.Monitors.Any(other => other.EntityId != null && (other.EntityId == e.ParentEntityId || other.EntityId == e.Id)
                    && other.Status != MonitorStatus.Active)
            orderby m.LastSearchedAt == null, m.LastSearchedAt, a.Kind == EntityKind.AudioTrack descending, m.Id
            select m;

    private Task<int> PrioritizeAsync(Guid[] ids, CancellationToken token) =>
        db.Monitors.Where(m => ids.Contains(m.Id) && m.Status == MonitorStatus.Active && m.UpgradeChildAcquisitionId == null
                && m.LastSearchedAt != null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastSearchedAt, (DateTimeOffset?)null)
                .SetProperty(m => m.UpdatedAt, Now), token);

    public async Task<int?> CheckNowAsync(Guid? id, CancellationToken token) {
        if (!user.IsAdmin || !(await availability.ReadAsync(token)).UpgradeReady || !await AuthorizedAsync(token)) return null;
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var ids = new List<Guid>();
        if (id is Guid target) {
            if (!await InScopeAsync(target, token) || !await Visible.AnyAsync(e => e.Id == target && Supported.Contains(e.KindCode), token)) return null;
            ids.AddRange((await MissingAsync(target, token)).Take(50));
        } else {
            // Read older attempts first, skipping branch pauses without starving another family.
            var candidates = await Retryable(null).Where(m => m.LastSearchedAt != null)
                .Select(m => new { m.Id, m.EntityId }).Take(250).ToArrayAsync(token);
            foreach (var m in candidates) {
                if (m.EntityId is Guid entity && await InScopeAsync(entity, token)) ids.Add(m.Id);
                if (ids.Count == 50) break;
            }
        }
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (!await AuthorizedAsync(token)) return null;
        var count = await PrioritizeAsync(ids.ToArray(), token);
        var monitored = MonitoredContainers();
        await Checks.Where(c => monitored.Any(e => e.Id == c.EntityId && (!id.HasValue || e.Id == id || e.ParentEntityId == id)))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.CheckedAt, DateTimeOffset.UnixEpoch), token);
        await transaction.CommitAsync(token);
        return count;
    }

    public async Task<bool> SetScopeAsync(Guid id, ContentScopeRequest request, CancellationToken token) {
        if (!user.IsAdmin || !await availability.EnabledAsync(token)) return false;
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        if (!await Visible.AnyAsync(e => e.Id == id && Supported.Contains(e.KindCode), token)
            || !await Settings.AnyAsync(c => c.Enabled, token)
            || request.Enabled == true && !(await availability.ReadAsync(token)).UpgradeReady) return false;
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var row = await Scopes.SingleOrDefaultAsync(r => r.EntityId == id, token);
        if (request.Enabled.HasValue) {
            if (row == null) Scopes.Add(row = new() { EntityId = id });
            row.Enabled = request.Enabled.Value;
        } else if (row != null) Scopes.Remove(row);
        await db.SaveChangesAsync(token);
        if (request.Enabled == true) {
            var ids = (await MissingAsync(id, token)).Take(50).ToArray();
            await PrioritizeAsync(ids, token);
        }
        await Checks.Where(c => c.EntityId == id || db.Entities.Any(e => e.Id == c.EntityId && e.ParentEntityId == id)
                && !Scopes.Any(s => s.EntityId == c.EntityId))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.CheckedAt, DateTimeOffset.UnixEpoch).SetProperty(c => c.Finding, (string?)null), token);
        await transaction.CommitAsync(token);
        return true;
    }
}
