using Prismedia.Application.Files;

namespace Prismedia.Application.Jobs.Scanning;

/// <summary>
/// Identifies missing branches before any destructive reconciliation. A remaining sibling folder
/// proves nothing about a nested mount. Once held, each missing path must return or be accepted
/// explicitly, even if another file in that folder reappears first.
/// </summary>
public static class ScanRemovalGuard {
    /// <summary>
    /// Returns unapproved removals whose directory lost all scanned files, including folders where
    /// only a marker or sidecar remains. Root-level removals retain the ordinary mixed-library
    /// behavior when other media remain. The caller supplies the full current scan-kind view.
    /// </summary>
    public static IReadOnlyList<string> FindSuspectPaths(
        string rootPath, IReadOnlyList<FileSignature> removed, IReadOnlyList<FileSignature> current,
        IReadOnlySet<string> excluded, CancellationToken cancellationToken) {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        var comparer = FileSystemPathComparison.Comparer;
        var affected = new List<string>();
        HashSet<string>? populated = null;
        bool? rootHasFiles = null;
        foreach (var file in removed) {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsMedia(file.Path) || file.RemovalApproved || !FileSystemPathComparison.IsSameOrDescendant(root, file.Path)) continue;
            var parent = Path.GetDirectoryName(file.Path);
            if (parent == null || IsExcluded(file.Path, root, excluded)) continue;

            if (!file.StorageHold) {
                // A subtitle or metadata sidecar is not evidence that its media survived.
                populated ??= current.Where(signature => IsMedia(signature.Path))
                    .Select(signature => Path.GetDirectoryName(signature.Path)!).ToHashSet(comparer);
                if (comparer.Equals(parent, root)) {
                    // A marker or empty subdirectory left at an unmounted root is not evidence
                    // that storage is online. Keep ordinary deletions beside other media working.
                    if (populated.Count > 0 || (rootHasFiles ??= HasVisibleMedia(root))) continue;
                } else if (populated.Contains(parent)) continue;
            }
            affected.Add(file.Path);
        }
        return affected;
    }

    private static bool IsExcluded(string path, string root, IReadOnlySet<string> excluded) {
        if (excluded.Count == 0) return false;
        for (string? cursor = path; cursor != null; cursor = Path.GetDirectoryName(cursor)) {
            if (excluded.Contains(cursor)) return true;
            if (FileSystemPathComparison.Equals(cursor, root)) break;
        }
        return false;
    }

    private static bool IsMedia(string path) {
        var extension = Path.GetExtension(path);
        return SupportedExtensions.Video.Contains(extension) || SupportedExtensions.Image.Contains(extension) ||
            SupportedExtensions.ComicPage.Contains(extension) || SupportedExtensions.IsCompletePublication(path);
    }

    private static bool HasVisibleMedia(string root) {
        try {
            return Directory.EnumerateFiles(root).Any(path => !Path.GetFileName(path).StartsWith('.') && IsMedia(path));
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) {
            return false;
        }
    }
}
