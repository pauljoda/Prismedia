using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using Source = Prismedia.Domain.Entities.AssistantActivitySource;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Unifies retained receipts at read time. Only page keys and counts cross the union,
/// so the size of a model observation never depends on the size of the library.</summary>
internal sealed class EfAssistantActivityReader(PrismediaDbContext db, ICurrentUserContext user,
    EfEntityLibraryVisibilityFilter visibility, TimeProvider clock) : IAssistantActivityReader {
    private const int PageSize = 20;

    private sealed class Entry {
        public Guid Id { get; init; }
        public Source Source { get; init; }
        public DateTimeOffset At { get; init; }
        public bool Changed { get; init; }
        public bool Reversal { get; init; }
    }

    public async Task<AssistantActivityPage> ReadAsync(AssistantActivityQuery query, bool hideNsfw, CancellationToken token) {
        if (!user.IsAuthenticated || user.IsSystem) throw new UnauthorizedAccessException();
        if (!query.Valid) throw new ArgumentException("Invalid activity filter.", nameof(query));
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var hide = hideNsfw || !user.AllowNsfw;
        var now = clock.GetUtcNow();
        var end = query.AsOf is { } cutoff && cutoff < now ? cutoff.ToUniversalTime() : now;
        var start = query.Days == 0 || (end - DateTimeOffset.MinValue).TotalDays < query.Days
            ? DateTimeOffset.MinValue : end.AddDays(-query.Days);
        var catalog = visibility.ApplyCurrentUserVisibility(visibility.ApplyCollectionVisibility(db.Entities.AsNoTracking()
            .Where(e => !e.IsLibraryArchived && e.LifecycleClaimKind == null)));
        var visible = visibility.ApplyCatalogNsfwVisibility(catalog, hide);
        var safe = visibility.ApplyCatalogNsfwVisibility(catalog, true);
        var chats = from p in db.AssistantProposals.AsNoTracking()
            join r in db.VisibleRuns(user.UserId, !hide) on p.RunId equals r.Id
            where p.UserId == user.UserId
            select new { Proposal = p, r.ConversationId };
        var metadata = from r in db.MetadataReviews.AsNoTracking()
            join e in visible on r.EntityId equals e.Id
            where r.CollectionOwnerId == null || r.CollectionOwnerId == user.UserId
            select new { Review = r, e.Title, e.KindCode };
        var upgrades = from u in db.EpisodeUpgrades.AsNoTracking()
            join e in visible on u.EpisodeId equals e.Id
            join s in visible on u.SeriesId equals s.Id
            select new { Upgrade = u, e.Title, e.KindCode, Series = s.Title };
        var monitoring = from a in db.SeriesOptimizationEvents.AsNoTracking()
            join p in db.SeriesOptimizations on a.SeriesId equals p.SeriesId
            join s in visible on a.SeriesId equals s.Id
            where a.UserId == user.UserId && p.UserId == user.UserId && (!hide || p.HideNsfw)
            select new { Event = a, s.Title, s.KindCode };
        var searches = from a in db.Set<ContentRetryRow>().AsNoTracking()
            join e in safe on a.EntityId equals e.Id
            where a.At >= now.AddDays(-30)
            select new { Attempt = a, e.Title, e.KindCode, Parent = safe.Where(p => p.Id == e.ParentEntityId).Select(p => p.Title).FirstOrDefault() };
        var findings = from a in db.Set<ContentInspectionRow>().AsNoTracking()
            join e in safe on a.EntityId equals e.Id
            where a.ArchivedAt != null || a.Finding != null && a.CheckedAt > DateTimeOffset.UnixEpoch
            select new { Check = a, e.Title, e.KindCode, Parent = safe.Where(p => p.Id == e.ParentEntityId).Select(p => p.Title).FirstOrDefault() };

        var entries = chats.Select(c => new Entry { Reversal = false, Id = c.Proposal.Id, Source = Source.Chat,
            At = c.Proposal.DecidedAt ?? c.Proposal.CreatedAt,
            Changed = c.Proposal.Status == AssistantProposalStatus.Applied || c.Proposal.Status == AssistantProposalStatus.Undone });
        if (user.IsAdmin) {
            entries = entries.Concat(metadata.Select(m => new Entry { Reversal = false, Id = m.Review.Id, Source = Source.Metadata,
                At = m.Review.DismissedAt ?? m.Review.At,
                Changed = m.Review.Description != null || m.Review.Classification != null || m.Review.AdditionsJson != null }))
                .Concat(upgrades.Select(u => new Entry { Reversal = false, Id = u.Upgrade.ChildId, Source = Source.Upgrades,
                    At = u.Upgrade.InstalledAt ?? u.Upgrade.CreatedAt, Changed = u.Upgrade.InstalledAt != null }))
                .Concat(monitoring.Select(m => new Entry { Reversal = false, Id = m.Event.Id, Source = Source.Monitoring, At = m.Event.At, Changed = false }))
                .Concat(searches.Select(s => new Entry { Reversal = false, Id = s.Attempt.AttemptId, Source = Source.Searches, At = s.Attempt.At, Changed = false }))
                .Concat(findings.Select(f => new Entry { Reversal = false, Id = f.Check.EntityId, Source = Source.Findings,
                    At = f.Check.ArchivedAt ?? f.Check.CheckedAt, Changed = f.Check.ArchivedAt != null }))
                .Concat(metadata.Where(m => m.Review.UndoneAt != null).Select(m => new Entry { Reversal = true, Id = m.Review.Id,
                    Source = Source.Metadata, At = m.Review.UndoneAt!.Value, Changed = true }))
                .Concat(upgrades.Where(u => u.Upgrade.RestoredAt != null).Select(u => new Entry { Reversal = true, Id = u.Upgrade.ChildId,
                    Source = Source.Upgrades, At = u.Upgrade.RestoredAt!.Value, Changed = true }))
                .Concat(findings.Where(f => f.Check.RestoredAt != null).Select(f => new Entry { Reversal = true, Id = f.Check.EntityId,
                    Source = Source.Findings, At = f.Check.RestoredAt!.Value, Changed = true }));
        }
        entries = entries.Where(r => r.At >= start && r.At <= end);
        if (query.Source != null) {
            var source = query.Source.DecodeAs<Source>();
            entries = entries.Where(r => r.Source == source);
        }
        var groups = await entries.GroupBy(r => r.Source).Select(g => new { Source = g.Key, Total = g.Count(),
            Changes = g.Count(r => r.Changed) }).ToArrayAsync(token);
        var counts = groups.OrderBy(g => g.Source).Select(g => new AssistantActivityCount(g.Source.ToCode(), g.Total, g.Changes)).ToArray();
        var total = counts.Sum(c => query.ChangesOnly ? c.Changes : c.Total);
        if (query.ChangesOnly) entries = entries.Where(r => r.Changed);
        var page = await entries.OrderByDescending(r => r.At).ThenBy(r => r.Source).ThenBy(r => r.Id).ThenByDescending(r => r.Reversal)
            .Skip(query.Offset).Take(PageSize).ToArrayAsync(token);
        var items = new Dictionary<Entry, AssistantActivityItem>();
        foreach (var group in page.GroupBy(r => new { r.Source, r.Reversal })) {
            var keys = group.ToDictionary(r => r.Id);
            var ids = keys.Keys.ToArray();
            void Add(Guid id, string title, string detail, Guid? entity = null, string? kind = null, Guid? chat = null, Guid? series = null) {
                var entry = keys[id];
                items[entry] = new(entry.At, entry.Source.ToCode(), entry.Changed, title, detail, entity, kind, chat, series);
            }
            switch (group.Key.Source) {
                case Source.Chat:
                    var decisions = await chats.Where(c => ids.Contains(c.Proposal.Id))
                        .Select(c => new { c.Proposal.Id, c.Proposal.Status, c.Proposal.Action, c.Proposal.TargetsJson, c.Proposal.ValuesJson,
                            Setting = c.Proposal.Action == AssistantActionKind.SetSetting ? c.Proposal.Summary : null, c.ConversationId }).ToArrayAsync(token);
                    // Never replay a saved summary containing old titles, upload paths, arguments or prompts.
                    var targets = decisions.ToDictionary(c => c.Id, c => JsonSerializer.Deserialize<AssistantProposalTarget[]>(
                        c.TargetsJson, AssistantJson.Options)?.Select(t => t.EntityId).ToArray() ?? []);
                    var targetIds = targets.Values.SelectMany(t => t).Distinct().ToArray();
                    var titles = await visible.Where(e => targetIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Title, token);
                    foreach (var c in decisions) {
                        var current = targets[c.Id].Where(titles.ContainsKey).Select(id => titles[id]).ToArray();
                        var values = JsonSerializer.Deserialize<AssistantProposalValues>(c.ValuesJson, AssistantJson.Options);
                        var label = ActionLabel(c.Action, values);
                        var title = current.Length == 0 ? c.Setting ?? label : string.Join(", ", current.Take(4))
                            + (current.Length > 4 ? $" and {current.Length - 4} more" : "");
                        var status = c.Status.ToCode();
                        Add(c.Id, title, title == label ? status : $"{label} · {status}", chat: c.ConversationId);
                    }
                    break;
                case Source.Metadata:
                    foreach (var m in await metadata.Where(m => ids.Contains(m.Review.Id)).ToArrayAsync(token)) {
                        var r = m.Review;
                        var fields = new List<string>();
                        if (r.Description != null) fields.Add("description");
                        if (r.Classification != null) fields.Add("classification");
                        fields.AddRange(EfMetadataMonitor.ChangedFields(r));
                        var detail = fields.Count > 0 ? (group.Key.Reversal ? "Undone" : "Filled") + " · " + string.Join(", ", fields)
                            : (r.DismissedAt != null ? "Dismissed" : "No edit") + " · " + r.Reason;
                        Add(r.Id, m.Title, detail, r.EntityId, m.KindCode);
                    }
                    break;
                case Source.Upgrades:
                    foreach (var u in await upgrades.Where(u => ids.Contains(u.Upgrade.ChildId)).Select(u => new {
                        u.Upgrade, u.Series, u.Title, u.KindCode,
                        Status = db.Acquisitions.Where(a => a.Id == u.Upgrade.ChildId).Select(a => (AcquisitionStatus?)a.Status).FirstOrDefault()
                    }).ToArrayAsync(token)) {
                        var row = u.Upgrade;
                        Add(row.ChildId, WithParent(u.Series, u.Title), UpgradeDetail(row, u.Status, group.Key.Reversal, now),
                            row.EpisodeId, u.KindCode, series: row.SeriesId);
                    }
                    break;
                case Source.Monitoring:
                    foreach (var m in await monitoring.Where(m => ids.Contains(m.Event.Id))
                        .Select(m => new { m.Event.Id, m.Title, m.Event.Description, m.Event.SeriesId, m.KindCode, m.Event.ReportJson }).ToArrayAsync(token)) {
                        var detail = m.Description;
                        if (m.ReportJson is not null) {
                            using var report = JsonDocument.Parse(m.ReportJson);
                            var root = report.RootElement;
                            if (root.TryGetProperty(nameof(SeriesOptimizationReport.Total), out var totalEpisodes) &&
                                root.TryGetProperty(nameof(SeriesOptimizationReport.Attached), out var attached))
                                detail += $" · {attached.GetInt32()} of {totalEpisodes.GetInt32()} attached";
                            if (root.TryGetProperty(nameof(SeriesOptimizationReport.SearchNote), out var note) && note.GetString() is { } search)
                                detail += $" · {search}";
                        }
                        Add(m.Id, m.Title, detail, m.SeriesId, m.KindCode, series: m.SeriesId);
                    }
                    break;
                case Source.Searches:
                    foreach (var s in await searches.Where(s => ids.Contains(s.Attempt.AttemptId)).Select(s => new {
                        s.Attempt.AttemptId, s.Parent, s.Title, s.Attempt.EntityId, s.KindCode, s.Attempt.Result,
                        Imported = s.Attempt.Found == true && db.Acquisitions.Any(a => a.Id == s.Attempt.AcquisitionId &&
                            a.EntityId == s.Attempt.EntityId && a.Status == AcquisitionStatus.Imported)
                    }).ToArrayAsync(token))
                        Add(s.AttemptId, WithParent(s.Parent, s.Title), s.Result
                            + (s.Imported ? " · Linked acquisition now imported" : ""), s.EntityId, s.KindCode);
                    break;
                case Source.Findings:
                    foreach (var f in await findings.Where(f => ids.Contains(f.Check.EntityId)).ToArrayAsync(token))
                        Add(f.Check.EntityId, WithParent(f.Parent, f.Title), group.Key.Reversal ? "Restored audiobook entry" :
                            f.Check.ArchivedAt != null ? "Archived obsolete audiobook entry" : f.Check.Finding!, f.Check.EntityId, f.KindCode);
                    break;
            }
        }
        return new(end, query.Days, query.Source, query.ChangesOnly, query.Offset, total, user.IsAdmin, counts,
            page.Select(k => items.GetValueOrDefault(k)).OfType<AssistantActivityItem>().ToArray());
    }

    private static string WithParent(string? parent, string title) => parent == null ? title : $"{parent} · {title}";

    // Only measured evidence can leave the recovery receipt. Keep paths, hashes and release names local.
    private static string UpgradeDetail(EpisodeUpgradeRow row, AcquisitionStatus? status, bool reversal, DateTimeOffset now) {
        if (reversal) return "Original restored";
        var review = row.ReceiptJson == null ? null : EpisodeRecovery.Read(row).Review;
        if (row.InstalledAt is not { } installed) {
            var state = status?.ToCode().Replace('-', ' ') ?? "status unavailable";
            return $"No installation recorded · {state}" + (review == null ? "" : $" · {review.Summary}");
        }
        var detail = "Replacement installed";
        if (review?.Checks.FirstOrDefault() is { } comparison)
            detail += $" · {comparison.Label} {comparison.Detail}";
        if (row.RestoredAt != null) return detail + " · later restored";
        var deadline = installed.AddDays(EpisodeRecovery.RetentionDays);
        return row.ExpiredAt == null && deadline > now ? detail + $" · recovery window ends {deadline:u}" : detail;
    }

    private static string ActionLabel(AssistantActionKind kind, AssistantProposalValues? values) => kind switch {
        AssistantActionKind.AppCommand => values?.Command?.ActionSummary ?? "App command",
        AssistantActionKind.AddToCollection => "Collection addition",
        AssistantActionKind.SetFavorite => values?.Favorite switch { true => "Add to favorites", false => "Remove from favorites", _ => "Favorites" },
        AssistantActionKind.SetWatched => values?.Watched switch { true => "Mark watched", false => "Mark unwatched", _ => "Watch status" },
        AssistantActionKind.SetSetting => "Setting",
        AssistantActionKind.Rate => values?.Rating is int rating ? $"Rating {rating}" : "Clear rating",
        AssistantActionKind.Request => "Content request",
        AssistantActionKind.ImportAttachment => "Attachment import", _ => "App command"
    };
}
