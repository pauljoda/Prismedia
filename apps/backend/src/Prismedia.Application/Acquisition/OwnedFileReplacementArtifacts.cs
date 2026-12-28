namespace Prismedia.Application.Acquisition;

/// <summary>
/// Stable sidecar paths used by the crash-safe owned-file replacement protocol. They deliberately use
/// non-media suffixes so scans never import an in-progress or recoverable copy as another Entity.
/// </summary>
public static class OwnedFileReplacementArtifacts {
    public const string BackupSuffix = ".prismedia-bak";
    public const string StagedSuffix = ".prismedia-new";

    public static string BackupPath(string ownedPath) => Path.GetFullPath(ownedPath) + BackupSuffix;
    public static string StagedPath(string ownedPath) => Path.GetFullPath(ownedPath) + StagedSuffix;
    public static string CheckpointBackupPath(string ownedPath, Guid attemptId) =>
        Path.GetFullPath(ownedPath) + $".prismedia-bak-{attemptId:N}";
    public static string CheckpointEvidencePath(string ownedPath, Guid attemptId) =>
        Path.GetFullPath(ownedPath) + $".prismedia-incoming-{attemptId:N}";
}
