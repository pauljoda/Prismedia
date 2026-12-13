using Prismedia.Contracts.Photos;

namespace Prismedia.Application.Photos;

/// <summary>Reads collections and device backup folders as photo albums.</summary>
public interface IPhotoAlbumReader {
    /// <summary>
    /// Lists the albums the viewer may open. Collections without photos are left out, unless they are empty
    /// and could still become albums.
    /// </summary>
    Task<PhotoAlbumsResponse> ListAlbumsAsync(bool hideNsfw, CancellationToken cancellationToken);

    /// <summary>Reads one album, or null when the viewer may not open it.</summary>
    Task<PhotoAlbum?> GetAlbumAsync(Guid albumId, bool hideNsfw, CancellationToken cancellationToken);
}
