using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Photos;
using Prismedia.Contracts.Plugins;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Photos;

/// <summary>Adds tags to, and removes them from, several photos at once.</summary>
public sealed class PhotoTagEditor(IPhotoTagReader tags, IEntityMetadataPatchService metadata) {
    /// <summary>Most photos one request may change.</summary>
    public const int MaximumPhotos = 200;

    /// <summary>Applies the change to each photo whose tags differ from the result.</summary>
    /// <returns>Number of photos that changed.</returns>
    public async Task<int> ApplyAsync(PhotoTagsUpdateRequest request, CancellationToken cancellationToken) {
        var add = Names(request.Add);
        var remove = Names(request.Remove).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var current = await tags.GetTagNamesAsync(request.PhotoIds, cancellationToken);
        var updated = 0;
        foreach (var (photoId, names) in current) {
            var next = names.Where(name => !remove.Contains(name))
                .Concat(add)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (next.Length == names.Count && next.SequenceEqual(names, StringComparer.OrdinalIgnoreCase)) {
                continue;
            }

            var result = await metadata.ApplyPatchAsync(
                photoId,
                TagsOnly(next),
                EntityKind.Image.ToCode(),
                cancellationToken);
            if (result == EntityMetadataPatchResult.Applied) {
                updated++;
            }
        }
        return updated;
    }

    private static EntityMetadataUpdateRequest TagsOnly(IReadOnlyList<string> names) => new(
        [MetadataPatchField.Tags.ToCode()],
        new EntityMetadataPatch(
            Title: null,
            Description: null,
            ExternalIds: new Dictionary<string, string>(),
            Urls: [],
            Tags: names,
            Studio: null,
            Credits: [],
            Dates: new Dictionary<string, string>(),
            Stats: new Dictionary<string, int>(),
            Positions: new Dictionary<string, int>(),
            Classification: null));

    /// <summary>Trims names and drops blanks and repeats.</summary>
    public static IReadOnlyList<string> Names(IEnumerable<string> names) =>
        names.Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
}
