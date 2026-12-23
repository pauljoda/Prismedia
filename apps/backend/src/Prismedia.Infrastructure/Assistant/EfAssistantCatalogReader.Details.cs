using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;

namespace Prismedia.Infrastructure.Assistant;

public sealed partial class EfAssistantCatalogReader {
    private const int MaxCast = 25;
    private const int MaxListedMakers = 4;
    private static readonly string EpisodeCode = EntityKind.VideoEpisode.ToCode();
    private static readonly string SeasonCode = EntityKind.VideoSeason.ToCode();
    private static readonly string TagsCode = RelationshipKind.Tags.ToCode();
    private static readonly string StudioCode = RelationshipKind.Studio.ToCode();
    private static readonly string CastCode = RelationshipKind.Cast.ToCode();
    private static readonly string CreditsCode = RelationshipKind.Credits.ToCode();
    private static readonly string ActorCode = CreditRole.Actor.ToCode();

    /// <summary>
    /// Reads what people choose titles by, in a fixed number of queries. People and tags are filtered to
    /// what this person may see. Without <paramref name="withCast"/> only the makers are read, which keeps
    /// lists short.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, AssistantEntityDetails>> DetailsAsync(
        IReadOnlyDictionary<Guid, string> kinds, bool hideNsfw, bool withCast, CancellationToken cancellationToken) {
        var ids = kinds.Keys.ToArray();
        var codes = EfEntityReadService.ReleaseDateCodes;
        var releases = (await db.EntityDates.AsNoTracking()
            .Where(date => ids.Contains(date.EntityId) && codes.Contains(date.Code) && date.SortableValue != null)
            .Select(date => new { date.EntityId, date.SortableValue, date.Value }).ToArrayAsync(cancellationToken))
            .GroupBy(date => date.EntityId).ToDictionary(group => group.Key, group => group.MinBy(date => date.SortableValue)!);
        var ratings = await db.EntityClassifications.AsNoTracking().Where(row => ids.Contains(row.EntityId) && row.Value != null)
            .ToDictionaryAsync(row => row.EntityId, row => row.Value, cancellationToken);
        var lengths = await db.EntityTechnical.AsNoTracking().Where(row => ids.Contains(row.EntityId) && row.DurationSeconds > 0)
            .ToDictionaryAsync(row => row.EntityId, row => row.DurationSeconds!.Value, cancellationToken);
        var pages = await db.BookDetails.AsNoTracking().Where(row => ids.Contains(row.EntityId) && row.PageCount > 0)
            .ToDictionaryAsync(row => row.EntityId, row => row.PageCount, cancellationToken);
        var links = await ReadLinksAsync(ids, hideNsfw, withCast, cancellationToken);
        var userId = user.UserId;
        var states = await db.UserEntityStates.AsNoTracking().Where(state => state.UserId == userId && ids.Contains(state.EntityId))
            .ToDictionaryAsync(state => state.EntityId, cancellationToken);
        var episodes = await CountEpisodesAsync(kinds, userId, cancellationToken);

        return ids.ToDictionary(id => id, id => {
            var own = links[id].ToArray();
            var state = states.GetValueOrDefault(id);
            var counted = episodes.TryGetValue(id, out var count);
            var length = lengths.TryGetValue(id, out var seconds) ? seconds : counted ? count.TypicalSeconds : null;
            var finished = counted ? count.Owned > 0 && count.Watched >= count.Owned
                : state is not null && (state.CompletedAt ?? state.ProgressCompletedAt) is not null;
            var started = counted ? count.Watched > 0
                : state is not null && (state.ResumeSeconds > 0 || state.ProgressIndex > 0 || state.ProgressCurrentEntityId is not null);
            double? progress = finished || !started || counted || state is null ? null
                : state.ProgressTotal > 0 ? Math.Min(1, (double)state.ProgressIndex / state.ProgressTotal)
                : length is { } total ? Math.Min(1, state.ResumeSeconds / total) : null;
            var cast = own.Where(link => link.Code == CastCode || link.Role == ActorCode).Select(ToCredit).ToArray();
            var makers = own.Where(link => link.Code == CreditsCode && link.Role != ActorCode).Select(ToCredit).ToArray();
            return new AssistantEntityDetails(
                releases.GetValueOrDefault(id)?.SortableValue?.Year,
                releases.GetValueOrDefault(id)?.Value,
                ratings.GetValueOrDefault(id),
                length is { } value ? (int)Math.Round(value / 60) : null,
                pages.GetValueOrDefault(id),
                own.Where(link => link.Code == TagsCode).Select(link => link.Title).ToArray(),
                own.FirstOrDefault(link => link.Code == StudioCode)?.Title,
                withCast ? makers : makers.Take(MaxListedMakers).ToArray(),
                withCast ? cast.Take(MaxCast).ToArray() : null,
                HasProgress(kinds[id]) ? (finished ? EntityListStatus.Watched : started ? EntityListStatus.InProgress : EntityListStatus.Unwatched).ToCode() : null,
                progress,
                state?.LastActiveAt,
                state?.RatingValue,
                state?.IsFavorite == true,
                counted ? count.Watched : null,
                counted ? count.Owned : null);
        });
    }

    /// <summary>People, tags, studios and collections are never watched or read.</summary>
    private static bool HasProgress(string kind) => kind.DecodeAs<EntityKind>() is not (EntityKind.Person or EntityKind.Tag or EntityKind.Studio
        or EntityKind.Collection or EntityKind.MusicArtist or EntityKind.BookAuthor or EntityKind.AudioLibrary or EntityKind.Image or EntityKind.Gallery);

    private sealed record LinkedTitle(Guid OwnerId, string Code, Guid Id, string Title, string? Role, string? Character);

    private static AssistantCredit ToCredit(LinkedTitle link) => new(link.Id, link.Title, link.Role, link.Character);

    private async Task<ILookup<Guid, LinkedTitle>> ReadLinksAsync(Guid[] ids, bool hideNsfw, bool withCast, CancellationToken cancellationToken) {
        string[] wanted = withCast ? [TagsCode, StudioCode, CreditsCode, CastCode] : [TagsCode, StudioCode, CreditsCode];
        var links = await (
            from link in db.EntityRelationshipLinks.AsNoTracking()
            where ids.Contains(link.EntityId) && wanted.Contains(link.RelationshipCode)
            join target in db.Entities.AsNoTracking() on link.TargetEntityId equals target.Id
            orderby link.SortOrder, link.TargetEntityId
            select new { link.EntityId, link.RelationshipCode, target.Id, target.Title, link.MetadataJson }).ToArrayAsync(cancellationToken);
        var visible = (await VisibleAsync(links.Select(link => link.Id).Distinct().ToArray(), hideNsfw, cancellationToken)).ToHashSet();
        return links.Where(link => visible.Contains(link.Id)).Select(link => {
            var (role, character) = ReadCredit(link.MetadataJson);
            return new LinkedTitle(link.EntityId, link.RelationshipCode, link.Id, link.Title, role, character);
        }).ToLookup(link => link.OwnerId);
    }

    private static (string? Role, string? Character) ReadCredit(string? json) {
        if (string.IsNullOrWhiteSpace(json)) return default;
        try {
            using var document = JsonDocument.Parse(json);
            string? Read(string name) => document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            return (Read("role"), Read("character"));
        } catch (JsonException) {
            return default;
        }
    }

    /// <summary>Counts the owned and finished episodes below each series and season in the set, with how long one usually runs.</summary>
    private async Task<IReadOnlyDictionary<Guid, (int Owned, int Watched, double? TypicalSeconds)>> CountEpisodesAsync(
        IReadOnlyDictionary<Guid, string> kinds, Guid userId, CancellationToken cancellationToken) {
        var containers = kinds.Where(pair => pair.Value == SeriesCode || pair.Value == SeasonCode).Select(pair => pair.Key).ToArray();
        if (containers.Length == 0) return new Dictionary<Guid, (int, int, double?)>();
        var episodes = await (
            from episode in db.Entities.AsNoTracking()
            where episode.KindCode == EpisodeCode && !episode.IsLibraryArchived
            join parent in db.Entities.AsNoTracking() on episode.ParentEntityId equals parent.Id
            where containers.Contains(parent.Id) || (parent.ParentEntityId != null && containers.Contains(parent.ParentEntityId.Value))
            where db.EntityFiles.Any(file => file.EntityId == episode.Id && file.Role == EntityFileRole.Source)
            select new {
                Parent = parent.Id,
                Grandparent = parent.ParentEntityId,
                Watched = db.UserEntityStates.Any(state => state.UserId == userId && state.EntityId == episode.Id && state.CompletedAt != null),
                Seconds = db.EntityTechnical.Where(row => row.EntityId == episode.Id && row.DurationSeconds > 0).Select(row => row.DurationSeconds).FirstOrDefault()
            }).ToArrayAsync(cancellationToken);
        return containers.ToDictionary(id => id, id => {
            var own = episodes.Where(episode => episode.Parent == id || episode.Grandparent == id).ToArray();
            // The middle length, so a double-length finale does not stretch it.
            var lengths = own.Select(episode => episode.Seconds).OfType<double>().Order().ToArray();
            return (own.Length, own.Count(episode => episode.Watched), lengths.Length == 0 ? (double?)null : lengths[lengths.Length / 2]);
        });
    }
}
