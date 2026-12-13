namespace Prismedia.Application.PhotoBackup;

/// <summary>Remembers which library folders devices back up to, so their photos can be shown together.</summary>
public interface IPhotoBackupLog {
    /// <summary>Records a folder, and when a photo was last backed up to it.</summary>
    /// <param name="rootId">Library that holds the folder.</param>
    /// <param name="path">Library-relative path.</param>
    /// <param name="backedUpAt">Time of the backup, or null for a folder that has only been created.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    Task RecordAsync(Guid rootId, string path, DateTimeOffset? backedUpAt, CancellationToken cancellationToken);
}
