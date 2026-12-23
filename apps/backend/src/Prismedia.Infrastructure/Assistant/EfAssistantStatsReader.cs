using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Application.Security;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>
/// Adds up daily activity rows and finish events for the current person. Both the item played and the
/// series, artist or genre it counts toward must be visible to them.
/// </summary>
public sealed class EfAssistantStatsReader(PrismediaDbContext db, IAssistantCatalogReader catalog, ICurrentUserContext user) : IAssistantStatsReader {
    private const int ParentLevels = 3;
    private static readonly string TagsCode = RelationshipKind.Tags.ToCode();

    /// <inheritdoc />
    public async Task<AssistantStats> ReadAsync(
        DateOnly from, DateOnly to, ConsumptionActivityKind? activity, AssistantStatsGroup group, int limit, bool hideNsfw, CancellationToken cancellationToken) {
        var userId = user.UserId;
        var days = await db.EntityConsumptionDays.AsNoTracking()
            .Where(day => day.UserId == userId && day.ActivityDate >= from && day.ActivityDate <= to && (activity == null || day.Kind == activity))
            .Select(day => new { day.EntityId, day.Kind, day.ActivityDate, day.DurationSeconds }).ToArrayAsync(cancellationToken);
        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var finished = await db.EntityConsumptionEvents.AsNoTracking()
            .Where(item => item.UserId == userId && item.Kind == ConsumptionEventKind.Completed && item.OccurredAt >= start && item.OccurredAt < end)
            .GroupBy(item => item.EntityId).Select(items => new { items.Key, Count = items.Count() })
            .ToDictionaryAsync(items => items.Key, items => items.Count, cancellationToken);

        var items = await ReadItemsAsync(days.Select(day => day.EntityId).Concat(finished.Keys).Distinct().ToArray(), hideNsfw, cancellationToken);
        var seen = days.Where(day => items.ContainsKey(day.EntityId)).ToArray();
        var done = finished.Where(pair => items.TryGetValue(pair.Key, out var item) && (activity == null || ActivityOf(item.Kind) == activity))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        double Total(ConsumptionActivityKind kind) => seen.Where(day => day.Kind == kind).Sum(day => day.DurationSeconds);

        var seconds = seen.GroupBy(day => day.EntityId).ToDictionary(entries => entries.Key, entries => entries.Sum(day => day.DurationSeconds));
        var top = await RankAsync(items, seconds, done, group, limit, hideNsfw, cancellationToken);
        return new AssistantStats(Total(ConsumptionActivityKind.Viewing), Total(ConsumptionActivityKind.Listening), Total(ConsumptionActivityKind.Reading),
            done.Values.Sum(), seen.Select(day => day.ActivityDate).Distinct().Count(), top);
    }

    private sealed record Item(Guid Id, string Kind, string Title, Guid? ParentId);

    private async Task<Dictionary<Guid, Item>> ReadItemsAsync(IReadOnlyCollection<Guid> ids, bool hideNsfw, CancellationToken cancellationToken) {
        var visible = await catalog.VisibleAsync(ids, hideNsfw, cancellationToken);
        return await db.Entities.AsNoTracking().Where(entity => visible.Contains(entity.Id))
            .Select(entity => new Item(entity.Id, entity.KindCode, entity.Title, entity.ParentEntityId)).ToDictionaryAsync(item => item.Id, cancellationToken);
    }

    private async Task<IReadOnlyList<AssistantStatsEntry>> RankAsync(
        Dictionary<Guid, Item> items, Dictionary<Guid, double> seconds, Dictionary<Guid, int> finished,
        AssistantStatsGroup group, int limit, bool hideNsfw, CancellationToken cancellationToken) {
        var known = new Dictionary<Guid, Item>(items);
        if (group != AssistantStatsGroup.Item) {
            for (var level = 0; level < ParentLevels; level++) {
                var missing = known.Values.Select(item => item.ParentId).OfType<Guid>().Where(id => !known.ContainsKey(id)).Distinct().ToArray();
                if (missing.Length == 0) break;
                foreach (var parent in (await ReadItemsAsync(missing, hideNsfw, cancellationToken)).Values) known.TryAdd(parent.Id, parent);
            }
        }

        // Which entries each played item counts toward.
        IReadOnlyDictionary<Guid, Guid[]> targets;
        if (group == AssistantStatsGroup.Genre) {
            var owners = known.Keys.ToArray();
            var links = await db.EntityRelationshipLinks.AsNoTracking().Where(link => owners.Contains(link.EntityId) && link.RelationshipCode == TagsCode)
                .Select(link => new { link.EntityId, link.TargetEntityId }).ToArrayAsync(cancellationToken);
            foreach (var tag in (await ReadItemsAsync(links.Select(link => link.TargetEntityId).Distinct().ToArray(), hideNsfw, cancellationToken)).Values) known.TryAdd(tag.Id, tag);
            var tags = links.Where(link => known.ContainsKey(link.TargetEntityId)).ToLookup(link => link.EntityId, link => link.TargetEntityId);
            targets = items.Keys.ToDictionary(id => id, id => Lineage(id, known).SelectMany(item => tags[item.Id]).Distinct().ToArray());
        } else if (group == AssistantStatsGroup.Title) {
            targets = items.Keys.ToDictionary(id => id, id => new[] { Heading(id, known) });
        } else {
            targets = items.Keys.ToDictionary(id => id, id => new[] { id });
        }

        return items.Keys.SelectMany(id => targets[id].Select(target => (Target: target, Seconds: seconds.GetValueOrDefault(id), Finished: finished.GetValueOrDefault(id))))
            .GroupBy(entry => entry.Target)
            .Select(entries => new AssistantStatsEntry(entries.Key, known[entries.Key].Kind, known[entries.Key].Title, entries.Sum(entry => entry.Seconds), entries.Sum(entry => entry.Finished)))
            .Where(entry => entry.Seconds > 0 || entry.Finished > 0)
            .OrderByDescending(entry => entry.Seconds).ThenByDescending(entry => entry.Finished).ThenBy(entry => entry.Title, StringComparer.OrdinalIgnoreCase)
            .Take(limit).ToArray();
    }

    private static IEnumerable<Item> Lineage(Guid id, IReadOnlyDictionary<Guid, Item> known) {
        for (var current = known.GetValueOrDefault(id); current is not null; current = current.ParentId is { } parent ? known.GetValueOrDefault(parent) : null) yield return current;
    }

    /// <summary>
    /// What people name when asked what they watched or listened to: the series of an episode and the artist of a track.
    /// A book stays itself rather than counting toward its author.
    /// </summary>
    private static Guid Heading(Guid id, IReadOnlyDictionary<Guid, Item> known) =>
        Lineage(id, known).TakeWhile(item => item.Kind.DecodeAs<EntityKind>() != EntityKind.BookAuthor).Last().Id;

    private static ConsumptionActivityKind ActivityOf(string kind) => kind.DecodeAs<EntityKind>() switch {
        EntityKind.Audio or EntityKind.AudioTrack or EntityKind.AudioLibrary => ConsumptionActivityKind.Listening,
        EntityKind.Book or EntityKind.BookVolume or EntityKind.BookChapter or EntityKind.ComicInstallment or EntityKind.ComicVolume or EntityKind.ComicSeries
            => ConsumptionActivityKind.Reading,
        _ => ConsumptionActivityKind.Viewing
    };
}
