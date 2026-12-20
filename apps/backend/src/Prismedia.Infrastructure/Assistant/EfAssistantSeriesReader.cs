using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Application.Security;
using Prismedia.Application.Requests;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Reads direct and season-nested episodes, grouping source references locally without exposing paths.</summary>
public sealed class EfAssistantSeriesReader(PrismediaDbContext db, EfEntityLibraryVisibilityFilter visibility,
    ICurrentUserContext user, IWantedSuppressionStore suppressions) : IAssistantSeriesReader {
    private const int EpisodeLimit = 5000;

    /// <inheritdoc />
    public async Task<AssistantSeriesSnapshot?> ReadAsync(Guid seriesId, bool hideNsfw, bool includeActivity, CancellationToken cancellationToken) {
        if (includeActivity && !user.IsAdmin) return null;
        await visibility.RequiresCurrentUserVisibilityAsync(cancellationToken);
        var visible = visibility.ApplyCatalogNsfwVisibility(visibility.ApplyCurrentUserVisibility(db.Entities.AsNoTracking()
            .Where(item => !item.IsLibraryArchived && item.LifecycleClaimKind == null)), hideNsfw);
        var title = await visible.Where(item => item.Id == seriesId && item.KindCode == EntityKind.VideoSeries.ToCode())
            .Select(item => item.Title).SingleOrDefaultAsync(cancellationToken);
        if (title is null) return null;
        var seasons = await visible.Where(item => item.ParentEntityId == seriesId && item.KindCode == EntityKind.VideoSeason.ToCode())
            .Select(item => item.Id).ToArrayAsync(cancellationToken);
        var parents = seasons.Append(seriesId).ToArray();
        var episodes = await visible.Where(item => item.KindCode == EntityKind.VideoEpisode.ToCode()
                && item.ParentEntityId.HasValue && parents.Contains(item.ParentEntityId.Value))
            .OrderBy(item => item.Id).Take(EpisodeLimit + 1)
            .Select(item => new { item.Id, item.Title, Parent = item.ParentEntityId!.Value, item.IsWanted }).ToArrayAsync(cancellationToken);
        if (episodes.Length > EpisodeLimit) throw new AssistantRunException("This series is too large for a complete check.");
        var ids = episodes.Select(item => item.Id).ToArray();
        var all = ids.Concat(parents).ToArray();
        var positions = (await db.EntityPositions.AsNoTracking().Where(item => all.Contains(item.EntityId)
                && (item.Code == EntityPositionCodes.Season || item.Code == EntityPositionCodes.Episode))
            .Select(item => new { item.EntityId, item.Code, item.Value }).ToArrayAsync(cancellationToken))
            .ToDictionary(item => (item.EntityId, item.Code), item => (int?)item.Value);
        int? Season(Guid id) => positions.GetValueOrDefault((id, EntityPositionCodes.Season));
        var duplicateSeasons = seasons.Select(Season).OfType<int>().GroupBy(number => number)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
        var files = await db.EntityFiles.AsNoTracking().Where(item => ids.Contains(item.EntityId) && item.Role == EntityFileRole.Source)
            .Select(item => new { item.EntityId, item.Path }).ToArrayAsync(cancellationToken);
        var sources = files.ToLookup(item => item.EntityId);
        var shared = files.Where(item => !string.IsNullOrWhiteSpace(item.Path)).GroupBy(item => item.Path)
            .Where(group => group.Select(item => item.EntityId).Distinct().Count() > 1).Select(group => group.Key).ToHashSet();
        var dates = (await db.EntityDates.AsNoTracking().Where(item => ids.Contains(item.EntityId)
                && (item.Code == EntityDateType.Air.ToCode() || item.Code == EntityDateType.FirstAir.ToCode()))
            .Select(item => new { item.EntityId, item.Value }).ToArrayAsync(cancellationToken))
            .ToLookup(item => item.EntityId, item => item.Value);
        var activity = includeActivity ? await ActivityAsync(all, cancellationToken) : null;
        return new AssistantSeriesSnapshot(title, episodes.Select(item => {
            var parentNumber = item.Parent == seriesId ? null : Season(item.Parent);
            var number = Season(item.Id) ?? parentNumber;
            var conflict = parentNumber.HasValue && number != parentNumber || number.HasValue && duplicateSeasons.Contains(number.Value);
            var airDates = dates[item.Id].Distinct().ToArray();
            var notes = new List<string>();
            if (activity is not null) {
                notes.AddRange(activity[item.Id]);
                if (item.Parent != seriesId) notes.AddRange(activity[item.Parent].Select(note => $"Season · {note}"));
                notes.AddRange(activity[seriesId].Select(note => $"Series · {note}"));
            }
            return new AssistantEpisodeSnapshot(item.Id, item.Title, number, positions.GetValueOrDefault((item.Id, EntityPositionCodes.Episode)),
                conflict, parentNumber.HasValue && !Season(item.Id).HasValue, item.IsWanted, sources[item.Id].Count(), sources[item.Id].Any(file => shared.Contains(file.Path)),
                airDates.Length == 1 ? airDates[0] : null, notes);
        }).ToArray());
    }

    private async Task<ILookup<Guid, string>> ActivityAsync(Guid[] ids, CancellationToken cancellationToken) {
        var identities = await db.EntityExternalIds.AsNoTracking().Where(item => ids.Contains(item.EntityId))
            .Select(item => new { item.EntityId, item.Provider, item.Value })
            .Concat(db.EntityProviderIdentities.AsNoTracking().Where(item => ids.Contains(item.EntityId))
                .Select(item => new { item.EntityId, Provider = item.IdentityNamespace, Value = item.IdentityValue }))
            .ToArrayAsync(cancellationToken);
        var bindings = identities.Select(item => (item.EntityId, Identity: new ExternalIdentity(item.Provider, item.Value))).ToArray();
        var excluded = await suppressions.FilterSuppressedAsync(bindings.Select(item => item.Identity).Distinct().ToArray(), cancellationToken);
        var monitors = await db.Monitors.AsNoTracking().Where(item => item.EntityId.HasValue && ids.Contains(item.EntityId.Value))
            .Select(item => new { Id = item.EntityId!.Value, item.Status }).ToArrayAsync(cancellationToken);
        var work = await db.Acquisitions.AsNoTracking().Where(item => item.EntityId.HasValue && ids.Contains(item.EntityId.Value))
            .Select(item => new { Id = item.EntityId!.Value, item.Status }).Distinct().ToArrayAsync(cancellationToken);
        var history = await db.AcquisitionHistory.AsNoTracking().Where(item => item.EntityId.HasValue && ids.Contains(item.EntityId.Value))
            .GroupBy(item => item.EntityId!.Value)
            .Select(group => group.OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.Id)
                .Select(item => new { Id = item.EntityId!.Value, item.Event }).First()).ToArrayAsync(cancellationToken);
        var notes = monitors.Select(item => (item.Id, Note: $"Monitor {item.Status.ToCode()}"))
            .Concat(bindings.Where(item => excluded.Contains(item.Identity)).Select(item => (Id: item.EntityId, Note: "Previously removed from Wanted")))
            .Concat(work.Select(item => (item.Id, Note: $"Acquisition {item.Status.ToCode().Replace('-', ' ')}")))
            .Concat(history.Select(item => (item.Id, Note: $"Last event: {item.Event.ToCode().Replace('-', ' ')}")));
        return notes.Distinct().ToLookup(item => item.Id, item => item.Note);
    }
}
