using Prismedia.Application.Entities;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Plugins;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>The stored details a correction may replace, exactly as they are now.</summary>
/// <param name="EntityId">Item.</param>
/// <param name="Kind">Entity kind code.</param>
/// <param name="Title">Title.</param>
/// <param name="Description">Description, if any.</param>
/// <param name="Dates">Every stored date by its code from <c>EntityDateType</c>.</param>
/// <param name="Tags">Tag names in stored order.</param>
public sealed record AssistantStoredDetails(
    Guid EntityId, string Kind, string Title, string? Description, IReadOnlyDictionary<string, string> Dates, IReadOnlyList<string> Tags);

/// <summary>Reads stored details for a correction and its undo.</summary>
public interface IAssistantDetailsReader {
    /// <summary>Reads each item that still exists.</summary>
    Task<IReadOnlyList<AssistantStoredDetails>> ReadAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}

/// <summary>Works out what a correction leaves behind, and saves it through the ordinary metadata editor.</summary>
public static class AssistantDetails {
    /// <summary>Dates that say when a work came out.</summary>
    private static readonly EntityDateType[] ReleaseTypes = [
        EntityDateType.Premiere, EntityDateType.TheatricalRelease, EntityDateType.StreamingRelease, EntityDateType.DigitalRelease,
        EntityDateType.PhysicalRelease, EntityDateType.Air, EntityDateType.FirstAir, EntityDateType.Publication, EntityDateType.Release
    ];

    /// <summary>Stored release dates, earliest first. The first one is what the app shows as the release.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Releases(AssistantStoredDetails stored) => stored.Dates
        .Where(date => date.Key.TryDecodeAs<EntityDateType>(out var type) && ReleaseTypes.Contains(type))
        .OrderBy(date => date.Value, StringComparer.Ordinal).ToArray();

    /// <summary>Returns the details after <paramref name="edit"/>.</summary>
    public static AssistantStoredDetails After(AssistantStoredDetails stored, AssistantDetailsEdit edit) {
        var dates = new Dictionary<string, string>(stored.Dates);
        if (edit.ReleaseDate is { } date) dates[Releases(stored).Select(item => item.Key).FirstOrDefault() ?? ReleaseCode(stored.Kind)] = date;
        var removed = edit.RemoveTags.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return stored with {
            Title = edit.Title ?? stored.Title,
            Description = edit.Description ?? stored.Description,
            Dates = dates,
            Tags = stored.Tags.Where(tag => !removed.Contains(tag)).Concat(edit.AddTags).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        };
    }

    /// <summary>Whether two sets of details hold the same values. Tag order does not matter.</summary>
    public static bool Same(AssistantStoredDetails left, AssistantStoredDetails right) =>
        left.Title == right.Title && (left.Description ?? string.Empty) == (right.Description ?? string.Empty)
        && left.Dates.Count == right.Dates.Count && left.Dates.All(date => right.Dates.TryGetValue(date.Key, out var value) && value == date.Value)
        && left.Tags.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(right.Tags);

    /// <summary>Saves the fields that differ. Returns false when the item is gone.</summary>
    public static async Task<bool> SaveAsync(
        IEntityMetadataPatchService metadata, AssistantStoredDetails current, AssistantStoredDetails next, CancellationToken cancellationToken) {
        var fields = new List<string>();
        if (current.Title != next.Title) fields.Add(MetadataPatchField.Title.ToCode());
        if ((current.Description ?? string.Empty) != (next.Description ?? string.Empty)) fields.Add(MetadataPatchField.Description.ToCode());
        if (!Same(current with { Dates = next.Dates }, current)) fields.Add(MetadataPatchField.Dates.ToCode());
        if (!Same(current with { Tags = next.Tags }, current)) fields.Add(MetadataPatchField.Tags.ToCode());
        if (fields.Count == 0) return true;
        // Dates and tags are replaced as whole sets, so everything unchanged has to be sent along.
        var patch = new EntityMetadataPatch(next.Title, next.Description, new Dictionary<string, string>(), [], next.Tags, null, [], next.Dates,
            new Dictionary<string, int>(), new Dictionary<string, int>(), null);
        return await metadata.ApplyPatchAsync(current.EntityId, new EntityMetadataUpdateRequest(fields, patch), current.Kind, cancellationToken)
            == EntityMetadataPatchResult.Applied;
    }

    private static string ReleaseCode(string kind) => (kind.DecodeAs<EntityKind>() switch {
        EntityKind.VideoSeries or EntityKind.VideoSeason => EntityDateType.FirstAir,
        EntityKind.VideoEpisode => EntityDateType.Air,
        EntityKind.Book or EntityKind.ComicSeries or EntityKind.ComicInstallment or EntityKind.ComicVolume => EntityDateType.Publication,
        _ => EntityDateType.Release
    }).ToCode();
}
