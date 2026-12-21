using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Application.Assistant.Moments;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>
/// Catalog reads for assistant tools. Every query is narrowed by the current user's library
/// visibility and adult-content limit before anything is returned.
/// </summary>
public sealed class EfAssistantCatalogReader(PrismediaDbContext db, EfEntityLibraryVisibilityFilter visibility) : IAssistantCatalogReader, IAssistantTitleRecall {
    private static readonly string SeriesCode = EntityKind.VideoSeries.ToCode();
    private static readonly string[] TitleKinds = [EntityKind.VideoSeries.ToCode(), EntityKind.Movie.ToCode(), EntityKind.Video.ToCode()];
    private static readonly string AirCode = EntityDateType.Air.ToCode();
    private static readonly string FirstAirCode = EntityDateType.FirstAir.ToCode();

    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantRecalledList>> RecallAsync(Guid runId, Guid userId, bool hideNsfw, CancellationToken cancellationToken) {
        var results = await (
            from item in db.AssistantRunEvents.AsNoTracking()
            join run in db.AssistantRuns.AsNoTracking() on item.RunId equals run.Id
            where run.Id == runId && run.UserId == userId && item.Kind == AssistantEventKind.ToolResult
                && EF.Functions.JsonExists(item.PayloadJson, "titleIds")
            orderby item.Sequence
            select item.PayloadJson).ToArrayAsync(cancellationToken);
        var lists = results.Select(json => JsonSerializer.Deserialize<AssistantToolResultEvent>(json, AssistantJson.Options))
            .OfType<AssistantToolResultEvent>().Where(result => result.TitleIds is { Count: > 0 } && result.Error is null).ToArray();
        var ids = lists.SelectMany(list => list.TitleIds!).Distinct().ToArray();
        var visible = await VisibleAsync(ids, hideNsfw, cancellationToken);
        var facts = (await FactsAsync(visible, cancellationToken)).ToDictionary(item => item.Id);
        return lists.Select(list => new AssistantRecalledList(list.Tool, list.TitleIds!.Select(id => facts.GetValueOrDefault(id)).ToArray())).ToArray();
    }

    /// <inheritdoc />
    public async Task<AssistantEntityFacts?> GetAsync(Guid entityId, bool hideNsfw, CancellationToken cancellationToken) =>
        (await FactsAsync(await VisibleAsync([entityId], hideNsfw, cancellationToken), cancellationToken)).FirstOrDefault();

    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantEntityFacts>> ListChildrenAsync(Guid entityId, bool hideNsfw, int limit, CancellationToken cancellationToken) {
        var children = await db.Entities.AsNoTracking().Where(entity => entity.ParentEntityId == entityId && !entity.IsLibraryArchived)
            .Select(entity => entity.Id).Take(limit).ToArrayAsync(cancellationToken);
        var facts = await FactsAsync(await VisibleAsync(children, hideNsfw, cancellationToken), cancellationToken);
        return facts.OrderBy(fact => fact.SeasonNumber ?? int.MaxValue).ThenBy(fact => fact.EpisodeNumber ?? int.MaxValue)
            .ThenBy(fact => fact.Title, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<(SubtitleCue Cue, string Language, string? Track)>> ReadCuesAsync(
        Guid entityId, double fromSeconds, double toSeconds, bool hideNsfw, CancellationToken cancellationToken) {
        if ((await VisibleAsync([entityId], hideNsfw, cancellationToken)).Count == 0) return [];
        var tracks = await (
            from subtitle in db.EntitySubtitles.AsNoTracking()
            where subtitle.EntityId == entityId
            join index in db.SubtitleCueIndexes.AsNoTracking() on subtitle.Id equals index.SubtitleId
            where index.CueCount > 0
            select new { subtitle.Id, subtitle.Language, subtitle.Label, subtitle.IsDefault })
            .ToArrayAsync(cancellationToken);
        var track = tracks.OrderByDescending(item => item.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(item => item.IsDefault).ThenBy(item => item.Id).FirstOrDefault();
        if (track is null) return [];
        var cues = await db.SubtitleCues.AsNoTracking()
            .Where(cue => cue.SubtitleId == track.Id && cue.EndSeconds >= fromSeconds && cue.StartSeconds <= toSeconds)
            .OrderBy(cue => cue.StartSeconds).Take(200)
            .Select(cue => new { cue.Ordinal, cue.StartSeconds, cue.EndSeconds, cue.Text })
            .ToArrayAsync(cancellationToken);
        return cues.Select(cue => (new SubtitleCue(cue.Ordinal, cue.StartSeconds, cue.EndSeconds, cue.Text), track.Language, (string?)track.Label)).ToArray();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantEntityFacts>> FindTitlesAsync(string query, bool hideNsfw, int limit, CancellationToken cancellationToken) {
        var pattern = "%" + query.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        var direct = db.Entities.AsNoTracking()
            .Where(entity => TitleKinds.Contains(entity.KindCode) && !entity.IsLibraryArchived && EF.Functions.ILike(entity.Title, pattern))
            .Select(entity => entity.Id);
        var aliases = db.EntityAlternativeTitles.AsNoTracking()
            .Where(alias => EF.Functions.ILike(alias.Title, pattern))
            .Join(db.Entities.Where(entity => TitleKinds.Contains(entity.KindCode) && !entity.IsLibraryArchived), alias => alias.EntityId, entity => entity.Id, (alias, entity) => entity.Id);
        var ids = await direct.Union(aliases).Take(200).ToArrayAsync(cancellationToken);
        var facts = await FactsAsync(await VisibleAsync(ids, hideNsfw, cancellationToken), cancellationToken);
        return facts
            .OrderByDescending(fact => string.Equals(fact.Title, query, StringComparison.OrdinalIgnoreCase) ||
                fact.AlternativeTitles.Any(alias => string.Equals(alias, query, StringComparison.OrdinalIgnoreCase)))
            .ThenByDescending(fact => fact.Title.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(fact => fact.ChildCount)
            .ThenBy(fact => fact.Title, StringComparer.OrdinalIgnoreCase)
            .Take(limit).ToArray();
    }

    /// <summary>Keeps only the identifiers the current user may see, applying the adult-content limit.</summary>
    public async Task<IReadOnlyList<Guid>> VisibleAsync(IReadOnlyCollection<Guid> ids, bool hideNsfw, CancellationToken cancellationToken) {
        if (ids.Count == 0) return [];
        await visibility.RequiresCurrentUserVisibilityAsync(cancellationToken);
        var query = db.Entities.AsNoTracking().Where(entity => ids.Contains(entity.Id) && !entity.IsLibraryArchived && entity.LifecycleClaimKind == null);
        query = visibility.ApplyCollectionVisibility(query);
        query = visibility.ApplyCurrentUserVisibility(query);
        query = visibility.ApplyCatalogNsfwVisibility(query, hideNsfw);
        return await query.Select(entity => entity.Id).ToArrayAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantEntityFacts>> ReadContextAsync(IReadOnlyCollection<Guid> ids, bool hideNsfw, CancellationToken cancellationToken) {
        var facts = await FactsAsync(await VisibleAsync(ids, hideNsfw, cancellationToken), cancellationToken);
        var seriesIds = facts.Select(item => item.SeriesId).OfType<Guid>().Distinct().ToArray();
        if (seriesIds.Length == 0) return facts;
        var visible = await VisibleAsync(seriesIds, hideNsfw, cancellationToken);
        return facts.Select(item => item.SeriesId is { } id && !visible.Contains(id)
            ? item with { SeriesId = null, SeriesTitle = null } : item).ToArray();
    }

    /// <summary>Builds facts for already-visible Entities in a fixed number of queries.</summary>
    internal async Task<IReadOnlyList<AssistantEntityFacts>> FactsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) {
        if (ids.Count == 0) return [];
        var entities = await db.Entities.AsNoTracking().Where(entity => ids.Contains(entity.Id))
            .Select(entity => new { entity.Id, entity.KindCode, entity.Title, entity.ParentEntityId, entity.IsWanted })
            .ToArrayAsync(cancellationToken);
        var parentIds = entities.Select(entity => entity.ParentEntityId).OfType<Guid>().Distinct().ToArray();
        var parents = await db.Entities.AsNoTracking().Where(entity => parentIds.Contains(entity.Id))
            .Select(entity => new { entity.Id, entity.KindCode, entity.Title, entity.ParentEntityId }).ToDictionaryAsync(entity => entity.Id, cancellationToken);
        var grandparentIds = parents.Values.Select(parent => parent.ParentEntityId).OfType<Guid>().Distinct().ToArray();
        var grandparents = await db.Entities.AsNoTracking().Where(entity => grandparentIds.Contains(entity.Id))
            .Select(entity => new { entity.Id, entity.KindCode, entity.Title }).ToDictionaryAsync(entity => entity.Id, cancellationToken);
        var positions = (await db.EntityPositions.AsNoTracking().Where(position => ids.Contains(position.EntityId))
            .Select(position => new { position.EntityId, position.Code, position.Value }).ToArrayAsync(cancellationToken))
            .ToLookup(position => position.EntityId);
        var overviews = await db.EntityDescriptions.AsNoTracking().Where(description => ids.Contains(description.EntityId))
            .ToDictionaryAsync(description => description.EntityId, description => description.Value, cancellationToken);
        var dates = (await db.EntityDates.AsNoTracking()
            .Where(date => ids.Contains(date.EntityId) && (date.Code == AirCode || date.Code == FirstAirCode))
            .Select(date => new { date.EntityId, date.Value }).ToArrayAsync(cancellationToken))
            .GroupBy(date => date.EntityId).ToDictionary(group => group.Key, group => group.First().Value);
        var owned = await db.EntityFiles.AsNoTracking().Where(file => ids.Contains(file.EntityId) && file.Role == EntityFileRole.Source)
            .Select(file => file.EntityId).Distinct().ToHashSetAsync(cancellationToken);
        var childCounts = await db.Entities.AsNoTracking().Where(entity => entity.ParentEntityId != null && ids.Contains(entity.ParentEntityId.Value) && !entity.IsLibraryArchived)
            .GroupBy(entity => entity.ParentEntityId!.Value).Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Key, group => group.Count, cancellationToken);
        var aliases = (await db.EntityAlternativeTitles.AsNoTracking().Where(alias => ids.Contains(alias.EntityId))
            .Select(alias => new { alias.EntityId, alias.Title }).ToArrayAsync(cancellationToken))
            .ToLookup(alias => alias.EntityId, alias => alias.Title);

        return entities.Select(entity => {
            var parent = entity.ParentEntityId is { } parentId ? parents.GetValueOrDefault(parentId) : null;
            var grandparent = parent?.ParentEntityId is { } grandparentId ? grandparents.GetValueOrDefault(grandparentId) : null;
            (Guid Id, string Title)? series = parent?.KindCode == SeriesCode ? (parent.Id, parent.Title)
                : grandparent?.KindCode == SeriesCode ? (grandparent.Id, grandparent.Title) : null;
            int? Position(string code) => positions[entity.Id].FirstOrDefault(position => position.Code == code)?.Value;
            return new AssistantEntityFacts(entity.Id, entity.KindCode, entity.Title, parent?.Id, parent?.Title, series?.Id, series?.Title,
                Position(EntityPositionCodes.Season), Position(EntityPositionCodes.Episode), Position(EntityPositionCodes.AbsoluteEpisode),
                overviews.GetValueOrDefault(entity.Id), dates.GetValueOrDefault(entity.Id), owned.Contains(entity.Id), entity.IsWanted,
                childCounts.GetValueOrDefault(entity.Id), aliases[entity.Id].Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToArray());
        }).ToArray();
    }
}
