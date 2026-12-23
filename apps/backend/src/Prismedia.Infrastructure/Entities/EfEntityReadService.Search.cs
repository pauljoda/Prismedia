using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Acquisition;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Capabilities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

public sealed partial class EfEntityReadService {
    // Replace word separators with spaces and remove apostrophes. Keep meaningful symbols
    // such as + and # searchable. These substitutions require no database extension.
    private const string Separators = "-–—_:.,/()[]";
    private const string FoldFrom = "àáâãäåāçćčèéêëēìíîïīñòóôõöøōšùúûüūýÿž" + Separators + "'’";
    private static readonly string FoldTo = "aaaaaaaccceeeeeiiiiinooooooosuuuuuyyz" + new string(' ', Separators.Length);

    /// <summary>Dates that say when a work came out. Announcements and final episodes do not.</summary>
    internal static readonly string[] ReleaseDateCodes = ReleaseCalendarDateTypes.All
        .Where(type => type is not (EntityDateType.Announcement or EntityDateType.LastAir))
        .Select(type => type.ToCode()).ToArray();

    /// <summary>
    /// Rank titles and current aliases together, taking one best match per visible work before paging.
    /// The title and ID provide deterministic ordering between remakes or equal-ranked matches.
    /// </summary>
    private IQueryable<EntityRow> OrderByRelevance(IQueryable<EntityRow> visible, string? query) {
        if (string.IsNullOrWhiteSpace(query)) {
            return visible.OrderBy(entity => entity.SortName).ThenBy(entity => entity.Id);
        }

        var term = PrismediaDbContext.Translate(query.ToLowerInvariant(), FoldFrom, FoldTo)
            .Replace("  ", " ").Replace("  ", " ").Trim();
        if (term.Length == 0) return visible.Where(_ => false).OrderBy(entity => entity.Id);

        var titles = _db.Entities.AsNoTracking().Select(entity => new { entity.Id, entity.Title, Primary = true })
            .Concat(_db.CurrentAlternativeTitles().Select(alias => new { Id = alias.EntityId, alias.Title, Primary = false }));
        // Most titles are ASCII. Skip expensive translation when even one required word is
        // absent. Separators become spaces, so only an apostrophe can split that word in ASCII.
        // Non-ASCII names always reach the full comparison, including accented matches.
        var word = term.Split(' ').MaxBy(part => part.Length)!;
        var wholeWord = $" {term} ";
        var matches =
            from title in titles
            where title.Title.Length != PrismediaDbContext.Utf8Length(title.Title)
                || title.Title.ToLower().Replace("'", "").Contains(word)
            let name = PrismediaDbContext.Translate(title.Title.ToLower(), FoldFrom, FoldTo)
                .Replace("  ", " ").Replace("  ", " ").Trim()
            where name.Contains(term)
            let rank = name == term ? (title.Primary ? 0 : 1)
                : name.StartsWith(term) ? 2
                : (" " + name + " ").Contains(wholeWord) ? 3 : 4
            group rank by title.Id into work
            select new { Id = work.Key, Rank = work.Min() };

        return from entity in visible
               join hit in matches on entity.Id equals hit.Id
               orderby hit.Rank, entity.SortName, entity.Id
               select entity;
    }

    /// <summary>
    /// Match every requested person and tag. Count distinct targets so two credits for the same
    /// person cannot stand in for a missing tag. A hidden target behaves like a missing target.
    /// </summary>
    private IQueryable<EntityRow> RequireAllRelations(
        IQueryable<EntityRow> query, IReadOnlyCollection<Guid> relationIds, bool hideNsfw, bool enforceLibraryVisibility) {
        var ids = relationIds.Distinct().ToArray();
        var person = EntityKind.Person.ToCode();
        var tag = EntityKind.Tag.ToCode();
        var targets = _db.Entities.AsNoTracking().Where(target => ids.Contains(target.Id) &&
            !target.IsLibraryArchived && (target.KindCode == person || target.KindCode == tag));
        if (enforceLibraryVisibility) targets = ApplyEnabledLibraryVisibility(targets);
        targets = ApplyNsfwVisibility(targets, hideNsfw);

        var matchingIds =
            from link in _db.EntityRelationshipLinks
            join target in targets on link.TargetEntityId equals target.Id
            group link.TargetEntityId by link.EntityId into links
            where links.Distinct().Count() == ids.Length
            select links.Key;
        return query.Where(entity => matchingIds.Contains(entity.Id));
    }

    /// <summary>
    /// Keeps items whose earliest release falls within the given years, the same year search results show.
    /// </summary>
    private IQueryable<EntityRow> ApplyReleaseYears(IQueryable<EntityRow> query, int? from, int? to) {
        if (from is null && to is null) return query;
        var first = new DateOnly(Math.Clamp(from ?? 1, 1, 9999), 1, 1);
        var last = new DateOnly(Math.Clamp(to ?? 9999, 1, 9999), 12, 31);
        return query.Where(entity =>
            _db.EntityDates.Where(date => date.EntityId == entity.Id && ReleaseDateCodes.Contains(date.Code))
                .Min(date => date.SortableValue) >= first &&
            _db.EntityDates.Where(date => date.EntityId == entity.Id && ReleaseDateCodes.Contains(date.Code))
                .Min(date => date.SortableValue) <= last);
    }

    /// <summary>Resolve release years for just the visible page, preserving structural subtitles on children.</summary>
    private async Task<IReadOnlyList<EntityThumbnail>> WithSearchYearsAsync(
        IReadOnlyList<EntityThumbnail> page, CancellationToken cancellationToken) {
        var ids = page.Where(item => item.ParentEntityId is null).Select(item => item.Id).ToArray();
        if (ids.Length == 0) return page;

        var dates = await _db.EntityDates.AsNoTracking()
            .Where(date => ids.Contains(date.EntityId))
            .Select(date => new { date.EntityId, date.Code, date.SortableValue, date.Value })
            .ToArrayAsync(cancellationToken);
        var years = dates
            .Where(date => EntityDateTypeRegistry.Decode(date.Code) is { } type
                && type is not (EntityDateType.Announcement or EntityDateType.LastAir)
                && ReleaseCalendarDateTypes.All.Contains(type))
            .GroupBy(date => date.EntityId)
            .ToDictionary(group => group.Key, group => group
                .Min(date => date.SortableValue ?? EntityDateParser.Parse(date.Value)?.SortableValue)
                ?.ToString("yyyy", CultureInfo.InvariantCulture));
        return page.Select(item => years.TryGetValue(item.Id, out var year) && year is not null
            ? item with { Subtitle = year }
            : item).ToArray();
    }
}
