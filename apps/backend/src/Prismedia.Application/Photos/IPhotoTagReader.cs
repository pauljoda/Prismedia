using Prismedia.Contracts.Photos;

namespace Prismedia.Application.Photos;

/// <summary>Reads which tags photos have.</summary>
public interface IPhotoTagReader {
    /// <summary>Counts the tags of every photo that matches the filters.</summary>
    Task<PhotoTagsResponse> GetTagsAsync(PhotoQuery query, CancellationToken cancellationToken);

    /// <summary>Reads the tag names of individual photos. Identifiers that are not photos are left out.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>>> GetTagNamesAsync(
        IReadOnlyCollection<Guid> photoIds,
        CancellationToken cancellationToken);
}
