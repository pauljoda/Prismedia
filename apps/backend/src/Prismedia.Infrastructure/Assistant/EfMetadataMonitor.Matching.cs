using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Plugins;
using Prismedia.Domain.Capabilities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Plugins;

namespace Prismedia.Infrastructure.Assistant;

internal sealed partial class EfMetadataMonitor {
    private static readonly string[] Dates = [EntityDateType.Release.ToCode(), EntityDateType.FirstAir.ToCode(),
        EntityDateType.Air.ToCode(), EntityDateType.Premiere.ToCode(), EntityDateType.Publication.ToCode(), EntityDateType.TheatricalRelease.ToCode()];

    private async Task<MetadataFacts> FactsAsync(EntityRow entity, bool show, CancellationToken token) {
        var id = entity.Id;
        var parent = await Visible(show).AsNoTracking().SingleOrDefaultAsync(e => e.Id == entity.ParentEntityId, token);
        var series = parent?.ParentEntityId is { } grandparent
            ? await Visible(show).Where(e => e.Id == grandparent).Select(e => e.Title).SingleOrDefaultAsync(token) : null;
        var numbers = await db.EntityPositions.Where(p => p.EntityId == id || p.EntityId == entity.ParentEntityId)
            .Select(p => new { p.EntityId, p.Code, p.Value }).ToListAsync(token);
        int? Position(Guid? target, string code) => numbers.SingleOrDefault(n => n.EntityId == target && n.Code == code)?.Value;
        var ids = (await db.EntityExternalIds.Where(e => e.EntityId == id).Select(e => new { e.Provider, e.Value }).ToListAsync(token))
            .ToDictionary(e => e.Provider, e => e.Value, StringComparer.OrdinalIgnoreCase);
        var aliases = await db.CurrentAlternativeTitles().Where(e => e.EntityId == id).Select(e => e.Title).Take(10).ToArrayAsync(token);
        var dates = await db.EntityDates.Where(d => d.EntityId == id && Dates.Contains(d.Code)).Select(d => d.Value).ToArrayAsync(token);
        var year = dates.Select(value => EntityDateParser.Parse(value)?.SortableValue.Year).OfType<int>().Order().FirstOrDefault();
        var title = entity.Title;
        if (AutoIdentifyRunner.TryStripTrailingYear(title, out var stripped, out var parsed)) {
            title = stripped;
            if (year == 0) year = parsed;
        }
        var files = await (from source in db.MediaSources
            join file in db.EntityFiles on source.EntityFileId equals file.Id
            where source.EntityId == id && file.EntityId == id && file.Path == source.Path && file.Role == EntityFileRole.Source
            select new { source.Width, source.Height, source.VideoCodec, source.DurationSeconds, source.FrameRate,
                Shared = db.EntityFiles.Any(f => f.Role == EntityFileRole.Source && f.Path == file.Path && f.EntityId != id) })
            .Take(2).ToArrayAsync(token);
        var media = files is [{ Shared: false } fileInfo] ? fileInfo : null;
        var track = await db.SubtitleCueIndexes.Where(i => i.EntityId == id && i.CueCount > 0 && !i.Unreadable)
            .OrderByDescending(i => i.CueCount).Select(i => (Guid?)i.SubtitleId).FirstOrDefaultAsync(token);
        DialogueLine[] lines = track == null || files.Length > 1 || files.Any(f => f.Shared) ? [] :
            await db.SubtitleCues.Where(c => c.EntityId == id && c.SubtitleId == track)
                .OrderBy(c => c.Ordinal).Take(3000).Select(c => new DialogueLine(c.StartSeconds, c.Text.Substring(0, 240))).ToArrayAsync(token);
        return new(title, aliases, parent?.Title, series, year > 0 ? year : null,
            Position(id, EntityPositionCodes.Season) ?? Position(entity.ParentEntityId, EntityPositionCodes.Season),
            Position(id, EntityPositionCodes.Episode), entity.KindCode == EntityKind.VideoEpisode.ToCode(),
            media == null ? null : $"{media.Width}×{media.Height} {media.VideoCodec} · {media.DurationSeconds:F0}s · {media.FrameRate:F2} fps", ids, lines);
    }

    private async Task MatchAsync(MetadataLease lease, EntityRow entity, MetadataReviewRow review, CancellationToken token) {
        var config = await settings.GetAutoIdentifySettingsAsync(token);
        var providers = await plugins.ListProvidersAsync(entity.KindCode, token);
        var allowed = providers.Where(p => p.Enabled && p.Installed && p.MissingAuthKeys.Count == 0 && (!p.IsNsfw || entity.IsNsfw && lease.IncludeNsfw)).ToArray();
        var providerIds = AutoIdentifyProviderSelection.Select(config.Providers, allowed, entity.KindCode,
            await settings.GetIdentifyProviderSettingsAsync(token), _ => true);
        if (providerIds.Count == 0) {
            review.Reason = "No configured Identify plugin for this media type.";
            review.RetryAt = Now.AddDays(1);
            return;
        }
        var facts = await FactsAsync(entity, lease.IncludeNsfw, token);
        if (entity.ParentEntityId != null && facts.Parent == null) {
            review.Reason = "Parent unavailable. Check library visibility.";
            return;
        }
        EntityMetadataProposal? proposal = null;
        foreach (var provider in providerIds.Take(3)) {
            using var slot = gate?.TryEnterBackground();
            if (gate != null && slot == null || !await Current(lease).AnyAsync(token)) return;
            var response = await plugins.IdentifyAsync(entity.Id, provider, null, null, !lease.IncludeNsfw, token,
                cascadeChildren: false, hydrateRelationships: false);
            if (!response.Ok || response.Result == null || response.Result.Patch == null && response.Result.Candidates.Count == 0) continue;
            proposal = response.Result;
            review.Provider = provider;
            break;
        }
        if (proposal == null) {
            review.Reason = "No plugin match. Will check again in a week.";
            review.RetryAt = Now.AddDays(7);
            return;
        }
        if (!Allowed(proposal)) { review.Reason = "Plugin result does not match this target or visibility."; return; }
        var results = proposal.Patch != null ? new[] { Candidate(proposal) } :
            proposal.Candidates.Where(c => c.ExternalIds.Count > 0 && !string.IsNullOrWhiteSpace(c.Title)).Take(30).ToArray();
        var ranked = results.Select(c => (Choice: c, Signal: MetadataMatch.Evaluate(facts, c))).ToArray();
        // Preserve the plugin order for small lists. Never hide a second plausible match behind the model budget.
        if (ranked.Length > 6) ranked = ranked.OrderByDescending(item => item.Signal.Identity)
            .ThenByDescending(item => item.Signal.Strong(facts.IsEpisode)).ThenByDescending(item => item.Signal.Title)
            .ThenByDescending(item => item.Signal.Terms).ToArray();
        var choices = ranked.Take(6).Select(item => item.Choice).ToArray();
        var signals = ranked.Select(item => item.Signal).ToArray();
        var pick = Array.FindIndex(signals, s => s.Identity);
        if (pick < 0) {
            if (!Enumerable.Range(0, signals.Length).Any(i => MetadataMatch.Unique(facts, signals, i))
                || proposal.Patch == null && proposal.Candidates.Count > results.Length) {
                review.Reason = "Insufficient corroboration or conflicting catalog evidence.";
                return;
            }
            var model = await models.ResolveAsync(AssistantModelRole.Background, token);
            if (model == null || !model.Profile.Egress.Contains(AssistantEgressCategory.Metadata)) return;
            var today = Today;
            if (await Current(lease).Where(r => r.Day == null || r.Day != today || r.Calls < DailyLimit)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.Calls, r => r.Day == today ? r.Calls + 1 : 1)
                    .SetProperty(r => r.Day, today), token) != 1) {
                await Finish(lease, "Daily model limit reached. Resumes at midnight UTC.", today.AddDays(1), token);
                return;
            }
            review.Model = model.Profile.Model;
            review.SentExcerpts = model.Profile.Egress.Contains(AssistantEgressCategory.TranscriptExcerpts) && signals.Take(choices.Length).Any(s => s.Lines.Length > 0);
            pick = await MetadataMatch.ChooseAsync(model.Chat, MetadataMatch.Prompt(facts, choices, signals, review.SentExcerpts), choices.Length, token);
        }
        if (pick < 0) { review.Reason = "No confident selection. Review in Identify."; return; }
        var chosen = choices[pick];
        review.Match = Value(chosen.Title, 300);
        if (!MetadataMatch.Unique(facts, signals, pick)) {
            review.Reason = "Ambiguous candidates or insufficient evidence. Review in Identify.";
            return;
        }
        if (proposal.Patch == null) {
            using var slot = gate?.TryEnterBackground();
            if (gate != null && slot == null || !await Current(lease).AnyAsync(token)) return;
            var response = await plugins.IdentifyAsync(entity.Id, review.Provider!, new IdentifyQuery(null, null, chosen.ExternalIds),
                null, !lease.IncludeNsfw, token, cascadeChildren: false, hydrateRelationships: false);
            if (!response.Ok || response.Result?.Patch == null || !Allowed(response.Result)
                || !chosen.ExternalIds.Any(pair => response.Result.Patch.ExternalIds.GetValueOrDefault(pair.Key) == pair.Value)
                || chosen.ExternalIds.Any(pair => response.Result.Patch.ExternalIds.TryGetValue(pair.Key, out var value) && value != pair.Value)) {
                review.Reason = "Could not verify the selected provider identity.";
                return;
            }
            proposal = response.Result;
        }
        var patch = proposal.Patch;
        var final = MetadataMatch.Evaluate(facts, Candidate(proposal));
        var numbers = EntityMetadataPositionRules.Normalize(patch);
        var confidence = proposal.Confidence ?? chosen.Confidence;
        if (confidence >= 2) confidence /= 100;
        if (final.Conflict || !final.Strong(facts.IsEpisode) || !final.Identity && (confidence < (decimal)config.ConfidenceThreshold
            || confidence > 1 || facts.IsEpisode && (facts.Episode is not > 0 || facts.Season is not > 0))
            || !final.Identity && !final.Title && (facts.Parent == null || facts.Season != numbers.GetValueOrDefault(EntityPositionCodes.Season)
                || facts.Episode != numbers.GetValueOrDefault(EntityPositionCodes.Episode))
            || numbers.TryGetValue(EntityPositionCodes.Season, out var season) && facts.Season.HasValue && facts.Season != season
            || numbers.TryGetValue(EntityPositionCodes.Episode, out var episode) && facts.Episode.HasValue && facts.Episode != episode) {
            review.Reason = "The full plugin record did not confirm the match.";
            return;
        }
        review.Description = Value(patch.Description, 16000);
        review.Classification = Value(patch.Classification, 64);
        review.Reason = final.Identity ? "Exact provider ID." : final.Year && !facts.IsEpisode ? "Title and release year agree."
            : $"{(final.Title ? "Title" : "Season and episode number")} and {final.Terms} distinct synopsis terms agree with subtitles at {TimeSpan.FromSeconds(final.Lines[0].Seconds):g}.";
        if (review.Description == null && review.Classification == null) review.Reason += " No supported fields returned.";

        bool Allowed(EntityMetadataProposal item) =>
            EntityKindRegistry.Require(entity.KindCode) == item.TargetKind && (item.TargetEntityId == null || item.TargetEntityId == entity.Id)
            && (item.Patch?.Flags?.IsNsfw != true && !ContentClassificationNsfwPolicy.IsMature(item.Patch?.Classification)
                || entity.IsNsfw && lease.IncludeNsfw)
            && item.Patch?.RetiredExternalIds is not { Count: > 0 };
    }

    private static string? Value(string? text, int limit) =>
        string.IsNullOrWhiteSpace(text) || text.Length > limit || text.Contains('\0') ? null : text.Trim();

    private static EntitySearchCandidate Candidate(EntityMetadataProposal proposal) {
        var patch = proposal.Patch;
        var year = EntityMetadataDateNormalization.Normalize(patch).Where(d => Dates.Contains(d.Key))
            .Select(d => EntityDateParser.Parse(d.Value)?.SortableValue.Year).OfType<int>().Order().FirstOrDefault();
        return new(patch.ExternalIds, patch.Title ?? "", year > 0 ? year : null, patch.Description, null, null, Confidence: proposal.Confidence);
    }
}
