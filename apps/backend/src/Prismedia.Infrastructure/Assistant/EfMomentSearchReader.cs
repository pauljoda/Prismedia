using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant.Moments;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>
/// PostgreSQL full-text reads for moment search over the subtitle cue index, stored overviews and
/// titles. Each term is matched separately so the ranker can weigh rare terms higher. Results are
/// narrowed to playable video kinds the current user may see.
/// </summary>
public sealed class EfMomentSearchReader(PrismediaDbContext db, EfAssistantCatalogReader catalog) : IMomentSearchReader {
    private static readonly string[] MomentKinds = [EntityKind.VideoEpisode.ToCode(), EntityKind.Movie.ToCode(), EntityKind.Video.ToCode()];
    private const int RepeatedAcrossEntities = 6;

    private sealed record CueRow(Guid EntityId, Guid SubtitleId, double StartSeconds, double EndSeconds, string Text, string Language, string? Label);
    private sealed record TextRow(Guid EntityId, string Text);

    /// <inheritdoc />
    public async Task<MomentSearchHits> SearchAsync(MomentSearchQuery query, CancellationToken cancellationToken) {
        var scope = query.ScopeEntityId is { } scopeId ? await DescendantsAsync(scopeId, cancellationToken) : null;
        var cues = new List<MomentCueHit>();
        var texts = new List<MomentTextHit>();
        foreach (var term in query.Terms) {
            foreach (var row in await CueMatchesAsync(term, scope, query.HitLimitPerTerm, cancellationToken)) {
                cues.Add(new MomentCueHit(row.EntityId, row.SubtitleId, term, row.StartSeconds, row.EndSeconds, row.Text, row.Language, row.Label));
            }
            foreach (var row in await OverviewMatchesAsync(term, scope, cancellationToken)) {
                texts.Add(new MomentTextHit(row.EntityId, AssistantEvidenceKind.Overview, term, row.Text));
            }
            foreach (var row in await TitleMatchesAsync(term, scope, cancellationToken)) {
                texts.Add(new MomentTextHit(row.EntityId, AssistantEvidenceKind.Title, term, row.Text));
            }
        }

        var candidateIds = cues.Select(cue => cue.EntityId).Concat(texts.Select(text => text.EntityId)).Distinct().ToArray();
        var kinds = await db.Entities.AsNoTracking().Where(entity => candidateIds.Contains(entity.Id) && MomentKinds.Contains(entity.KindCode))
            .Select(entity => entity.Id).ToArrayAsync(cancellationToken);
        var visible = (await catalog.VisibleAsync(kinds, query.HideNsfw, cancellationToken)).ToHashSet();
        var facts = await catalog.FactsAsync(visible, query.HideNsfw, cancellationToken);
        var entities = facts.ToDictionary(fact => fact.Id, fact => new MomentEntityInfo(fact.Id, fact.Kind, fact.Title, fact.SeriesId,
            fact.SeriesTitle, fact.SeasonNumber, fact.EpisodeNumber, fact.Owned));

        // Several tracks of one episode often carry the same line; keep one copy per moment.
        var distinctCues = cues.Where(cue => visible.Contains(cue.EntityId))
            .GroupBy(cue => (cue.EntityId, cue.Term, Second: Math.Round(cue.StartSeconds), Text: MomentSearchService.NormalizeCue(cue.Text)))
            .Select(group => group.First()).ToArray();
        var repeated = distinctCues.GroupBy(cue => MomentSearchService.NormalizeCue(cue.Text))
            .Where(group => group.Select(cue => cue.EntityId).Distinct().Count() >= RepeatedAcrossEntities)
            .Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        var indexedTracks = await db.SubtitleCueIndexes.AsNoTracking().CountAsync(index => index.CueCount > 0, cancellationToken);
        return new MomentSearchHits(distinctCues, texts.Where(text => visible.Contains(text.EntityId)).ToArray(), entities, indexedTracks, repeated);
    }

    private Task<List<CueRow>> CueMatchesAsync(string term, Guid[]? scope, int limit, CancellationToken cancellationToken) => scope is null
        ? db.Database.SqlQuery<CueRow>($"""
            SELECT c.entity_id AS "EntityId", c.subtitle_id AS "SubtitleId", c.start_seconds AS "StartSeconds", c.end_seconds AS "EndSeconds",
                   c.text AS "Text", c.language AS "Language", s.label AS "Label"
            FROM subtitle_cues c JOIN entity_subtitles s ON s.id = c.subtitle_id
            WHERE c.search @@ (phraseto_tsquery('english', {term}) || phraseto_tsquery('simple', {term}))
            LIMIT {limit}
            """).ToListAsync(cancellationToken)
        : db.Database.SqlQuery<CueRow>($"""
            SELECT c.entity_id AS "EntityId", c.subtitle_id AS "SubtitleId", c.start_seconds AS "StartSeconds", c.end_seconds AS "EndSeconds",
                   c.text AS "Text", c.language AS "Language", s.label AS "Label"
            FROM subtitle_cues c JOIN entity_subtitles s ON s.id = c.subtitle_id
            WHERE c.entity_id = ANY({scope})
              AND c.search @@ (phraseto_tsquery('english', {term}) || phraseto_tsquery('simple', {term}))
            LIMIT {limit}
            """).ToListAsync(cancellationToken);

    private Task<List<TextRow>> OverviewMatchesAsync(string term, Guid[]? scope, CancellationToken cancellationToken) => scope is null
        ? db.Database.SqlQuery<TextRow>($"""
            SELECT d.entity_id AS "EntityId", d.value AS "Text" FROM entity_descriptions d
            WHERE to_tsvector('english', d.value) @@ phraseto_tsquery('english', {term})
            LIMIT 500
            """).ToListAsync(cancellationToken)
        : db.Database.SqlQuery<TextRow>($"""
            SELECT d.entity_id AS "EntityId", d.value AS "Text" FROM entity_descriptions d
            WHERE d.entity_id = ANY({scope}) AND to_tsvector('english', d.value) @@ phraseto_tsquery('english', {term})
            LIMIT 500
            """).ToListAsync(cancellationToken);

    private Task<List<TextRow>> TitleMatchesAsync(string term, Guid[]? scope, CancellationToken cancellationToken) => scope is null
        ? db.Database.SqlQuery<TextRow>($"""
            SELECT e.id AS "EntityId", e.title AS "Text" FROM entities e
            WHERE to_tsvector('english', e.title) @@ phraseto_tsquery('english', {term})
            LIMIT 500
            """).ToListAsync(cancellationToken)
        : db.Database.SqlQuery<TextRow>($"""
            SELECT e.id AS "EntityId", e.title AS "Text" FROM entities e
            WHERE e.id = ANY({scope}) AND to_tsvector('english', e.title) @@ phraseto_tsquery('english', {term})
            LIMIT 500
            """).ToListAsync(cancellationToken);

    /// <summary>The scope Entity and up to three levels beneath it (series, season, episode).</summary>
    private async Task<Guid[]> DescendantsAsync(Guid scopeId, CancellationToken cancellationToken) {
        var all = new List<Guid> { scopeId };
        var frontier = new[] { scopeId };
        for (var depth = 0; depth < 3 && frontier.Length > 0; depth++) {
            var parents = frontier;
            frontier = await db.Entities.AsNoTracking().Where(entity => entity.ParentEntityId != null && parents.Contains(entity.ParentEntityId.Value))
                .Select(entity => entity.Id).ToArrayAsync(cancellationToken);
            all.AddRange(frontier);
        }
        return all.ToArray();
    }
}
