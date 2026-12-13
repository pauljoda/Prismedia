using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;

namespace Prismedia.Contracts.Photos;

/// <summary>Photo albums the viewer may open.</summary>
/// <param name="Albums">Albums ordered by title.</param>
public sealed record PhotoAlbumsResponse(IReadOnlyList<PhotoAlbum> Albums);

/// <summary>Photos that belong together: a collection that holds photos, or a device's backup folder.</summary>
/// <param name="Id">Identifier to filter photos by. For a collection it is also the collection's identifier.</param>
/// <param name="Title">User-facing name.</param>
/// <param name="Kind">What decides which photos belong to the album.</param>
/// <param name="CanEdit">Whether the viewer may rename or delete the album and remove photos from it.</param>
/// <param name="RuleTreeJson">Rules a smart album follows.</param>
/// <param name="Location">Library folder a device backs up to.</param>
/// <param name="LastBackupAt">Last time a device stored a photo, or confirmed that one was already there.</param>
/// <param name="PhotoCount">Number of photos the viewer may see.</param>
/// <param name="Covers">Up to three photos: favorites first, then the highest rated, then the latest.</param>
public sealed record PhotoAlbum(
    Guid Id,
    string Title,
    PhotoAlbumKind Kind,
    bool CanEdit,
    string? RuleTreeJson,
    string? Location,
    DateTimeOffset? LastBackupAt,
    int PhotoCount,
    IReadOnlyList<EntityThumbnail> Covers);
