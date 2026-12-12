using Prismedia.Application.Files;

namespace Prismedia.Application.PhotoBackup;

/// <summary>A photo placed in a backup folder.</summary>
/// <param name="FileName">Name the photo is stored under.</param>
/// <param name="AlreadyStored">Whether an identical file was already there and nothing was written.</param>
public sealed record StoredPhoto(string FileName, bool AlreadyStored);

/// <summary>Verified description of an incoming photo.</summary>
/// <param name="Name">Original file name.</param>
/// <param name="Sha256">Expected SHA-256 of the content as hexadecimal text.</param>
/// <param name="CapturedAt">When the photo was taken; becomes the stored file's modification time.</param>
public sealed record IncomingPhoto(string Name, string Sha256, DateTimeOffset? CapturedAt);

/// <summary>
/// Append-only file storage for photo backups. A backup folder may already hold other files, so nothing
/// in it is ever overwritten: a different photo with a used name is stored beside it under a numbered name.
/// </summary>
public interface IPhotoBackupStorage {
    /// <summary>Finds an identical photo under its original or a numbered name.</summary>
    /// <returns>The stored file name, or null when the photo is not there.</returns>
    Task<string?> FindAsync(
        ResolvedFilePath folder, string name, long sizeBytes, string sha256, CancellationToken cancellationToken);

    /// <summary>
    /// Streams a photo into an existing folder. The file becomes visible under its final name only once
    /// all of it has arrived and matches its expected hash.
    /// </summary>
    Task<StoredPhoto> StoreAsync(
        ResolvedFilePath folder, IncomingPhoto photo, Stream content, CancellationToken cancellationToken);
}
