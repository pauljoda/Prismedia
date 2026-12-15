namespace Prismedia.Application.Jobs.Scanning;

/// <summary>
/// Tells a library folder that holds nothing at all from one that merely lost some media. A dropped
/// mount usually leaves its empty mount point behind, so an empty folder alone never proves that the
/// user removed the files.
/// </summary>
public static class LibraryRootContents {
    /// <summary>
    /// Whether the folder is missing or has no entries of any kind, including hidden files and empty
    /// subfolders. A folder that cannot be read throws, because its contents are unknown.
    /// </summary>
    /// <param name="rootPath">Absolute library folder path.</param>
    public static bool IsMissingOrEmpty(string rootPath) =>
        !Directory.Exists(rootPath) || !Directory.EnumerateFileSystemEntries(rootPath).Any();

    /// <summary>
    /// Whether the folder was reachable and empty when checked. Only meaningful right after a file in it
    /// was actually deleted or moved, which shows that the storage was still attached.
    /// </summary>
    /// <param name="rootPath">Absolute library folder path.</param>
    public static bool IsReachableAndEmpty(string rootPath) => IsEmptyIfReachable(rootPath) == true;

    /// <summary>
    /// Checks for a single directory entry without descending into subfolders. Null means the root
    /// could not be read, distinct from an accessible directory with no entries.
    /// </summary>
    public static bool? IsEmptyIfReachable(string rootPath) {
        try {
            return !Directory.EnumerateFileSystemEntries(rootPath).Any();
        } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or System.Security.SecurityException) {
            return null;
        }
    }
}
