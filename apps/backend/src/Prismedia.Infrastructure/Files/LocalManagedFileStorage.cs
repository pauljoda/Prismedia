using System.Collections.Concurrent;
using Prismedia.Application.Files;
using Prismedia.Contracts.Files;
using Prismedia.Domain.Entities;
using Prismedia.Contracts.Media;
using Prismedia.Contracts.System;

namespace Prismedia.Infrastructure.Files;

/// <summary>
/// Local disk adapter for watched-root filesystem operations. It assumes paths have already
/// been root-normalized by the application service, and adds disk-specific protections such
/// as symlink checks before writes and deletes.
/// </summary>
public sealed class LocalManagedFileStorage(ILibraryFileMutationGuard mutations) : IManagedFileStorage {
    /// <summary>Longest a directory detail may spend walking the tree for file count/size stats.</summary>
    private static readonly TimeSpan DirectoryStatsBudget = TimeSpan.FromSeconds(2);

    private const string TemporaryUploadPrefix = ".prismedia-upload-";
    private const string TemporaryUploadExtension = ".part";
    private static readonly TimeSpan AbandonedUploadAge = TimeSpan.FromDays(1);
    private readonly ConcurrentDictionary<string, DateTime> _uploadFoldersCleared = new(FileSystemPathComparison.Comparer);

    /// <inheritdoc />
    public Task<IReadOnlyList<FileEntry>> ListChildrenAsync(
        ResolvedFilePath directory,
        CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        var info = new DirectoryInfo(directory.AbsolutePath);
        if (!info.Exists) {
            throw new FileOperationException(ApiProblemCodes.NotFound, "Directory was not found.");
        }

        var entries = new List<FileEntry>();
        foreach (var child in SafeEnumerate(info)) {
            cancellationToken.ThrowIfCancellationRequested();
            if (child.Attributes.HasFlag(FileAttributes.Hidden)) {
                continue;
            }

            entries.Add(ToEntry(directory.Root.Id, directory.Root.Path, child));
        }

        return Task.FromResult<IReadOnlyList<FileEntry>>(entries
            .OrderByDescending(entry => entry.Kind == FileEntryKind.Directory)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray());
    }

    /// <inheritdoc />
    public Task<FileDetail> GetDetailAsync(
        ResolvedFilePath path,
        IReadOnlyList<FileLinkedEntity> linkedEntities,
        CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        var info = GetExistingInfo(path.AbsolutePath);
        var entry = ToEntry(path.Root.Id, path.Root.Path, info);

        long? dirFileCount = null;
        long? dirTotalSize = null;
        if (info is DirectoryInfo dir) {
            try {
                // The recursive walk is time-boxed: a library root can hold hundreds of thousands of
                // files (possibly over a network mount), and the Files page must never hang for the
                // duration of a full tree walk. A tree too big to finish inside the budget reports
                // null stats — the same degradation as a permission error — rather than a stale wait.
                var budget = System.Diagnostics.Stopwatch.StartNew();
                var budgetExceeded = false;
                long count = 0;
                long size = 0;
                foreach (var f in dir.EnumerateFiles("*", SearchOption.AllDirectories)) {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (budget.Elapsed > DirectoryStatsBudget) {
                        budgetExceeded = true;
                        break;
                    }

                    count++;
                    size += f.Length;
                }

                if (!budgetExceeded) {
                    dirFileCount = count;
                    dirTotalSize = size;
                }
            } catch (Exception ex) when (ex is not OperationCanceledException) {
                // Permission or I/O errors — leave nulls.
            }
        }

        return Task.FromResult(new FileDetail(
            entry,
            path.AbsolutePath,
            info.CreationTimeUtc == DateTime.MinValue
                ? null
                : new DateTimeOffset(info.CreationTimeUtc, TimeSpan.Zero),
            linkedEntities,
            entry.Kind == FileEntryKind.File && IsPreviewable(entry.MimeType),
            dirFileCount,
            dirTotalSize));
    }

    /// <inheritdoc />
    public Task<FileContentInfo> GetContentInfoAsync(
        ResolvedFilePath path,
        CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        var file = new FileInfo(path.AbsolutePath);
        if (!file.Exists) {
            throw new FileOperationException(ApiProblemCodes.NotFound, "File was not found.");
        }

        return Task.FromResult(new FileContentInfo(
            file.FullName,
            DetectMimeType(file.Name),
            new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero),
            file.Length));
    }

    /// <inheritdoc />
    public async Task CreateDirectoryAsync(ResolvedFilePath path, CancellationToken cancellationToken) {
        await using var protection = await mutations.EnterAsync([path.AbsolutePath], cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        EnsureNoSymlinkAncestor(path);
        if (File.Exists(path.AbsolutePath) || Directory.Exists(path.AbsolutePath)) {
            throw new FileConflictException($"A file or folder already exists at {path.RelativePath}.");
        }

        Directory.CreateDirectory(path.AbsolutePath);
    }

    /// <inheritdoc />
    public async Task WriteFileAsync(
        ResolvedFilePath path,
        Stream content,
        CancellationToken cancellationToken) {
        // The content lands in a hidden file beside the destination and takes its final name only when
        // complete, so an interrupted write never leaves a partial file that blocks a retry. A slow copy must
        // not hold the shared mutation lease, so it is taken to open the temporary file and again to publish.
        FileStream output;
        await using (await mutations.EnterAsync([path.AbsolutePath], cancellationToken)) {
            EnsureNoSymlinkAncestor(path);
            EnsureAvailable(path);
            var parent = Path.GetDirectoryName(path.AbsolutePath)!;
            Directory.CreateDirectory(parent);
            RemoveAbandonedUploads(parent);
            output = new FileStream(
                Path.Combine(parent, TemporaryUploadName(Guid.NewGuid())),
                FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }

        var temporary = output.Name;
        try {
            await using (output) {
                await content.CopyToAsync(output, cancellationToken);
                await output.FlushAsync(cancellationToken);
                output.Flush(flushToDisk: true);
            }

            await using var protection = await mutations.EnterAsync([path.AbsolutePath], cancellationToken);
            EnsureNoSymlinkAncestor(path);
            EnsureAvailable(path);
            try {
                File.Move(temporary, path.AbsolutePath, overwrite: false);
            } catch (IOException) when (File.Exists(path.AbsolutePath) || Directory.Exists(path.AbsolutePath)) {
                throw Conflict(path);
            }
        } catch {
            TryDelete(temporary);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task MoveAsync(
        ResolvedFilePath source,
        ResolvedFilePath target,
        CancellationToken cancellationToken) {
        await using var protection = await mutations.EnterAsync([source.AbsolutePath, target.AbsolutePath], cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        EnsureNoSymlinkAncestor(source);
        EnsureNoSymlinkAncestor(target);
        if (File.Exists(target.AbsolutePath) || Directory.Exists(target.AbsolutePath)) {
            throw new FileConflictException($"A file or folder already exists at {target.RelativePath}.");
        }

        var parent = Path.GetDirectoryName(target.AbsolutePath);
        if (!string.IsNullOrWhiteSpace(parent)) {
            Directory.CreateDirectory(parent);
        }

        if (Directory.Exists(source.AbsolutePath)) {
            Directory.Move(source.AbsolutePath, target.AbsolutePath);
            return;
        }

        if (File.Exists(source.AbsolutePath)) {
            File.Move(source.AbsolutePath, target.AbsolutePath);
            return;
        }

        throw new FileOperationException(ApiProblemCodes.NotFound, "Source path was not found.");
    }

    /// <inheritdoc />
    public async Task DeleteAsync(ResolvedFilePath path, CancellationToken cancellationToken) {
        await using var protection = await mutations.EnterAsync([path.AbsolutePath], cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        EnsureNoSymlinkAncestor(path);
        if (Directory.Exists(path.AbsolutePath)) {
            Directory.Delete(path.AbsolutePath, recursive: true);
            return;
        }

        if (File.Exists(path.AbsolutePath)) {
            File.Delete(path.AbsolutePath);
            return;
        }

        throw new FileOperationException(ApiProblemCodes.NotFound, "Path was not found.");
    }

    private static void EnsureAvailable(ResolvedFilePath path) {
        if (File.Exists(path.AbsolutePath) || Directory.Exists(path.AbsolutePath)) {
            throw Conflict(path);
        }
    }

    private static FileConflictException Conflict(ResolvedFilePath path) =>
        new($"A file or folder already exists at {path.RelativePath}.");

    /// <summary>Removes a temporary file without hiding the failure that made it useless.</summary>
    private static void TryDelete(string path) {
        try {
            File.Delete(path);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // A later cleanup of this folder clears it as abandoned.
        }
    }

    private static string TemporaryUploadName(Guid id) =>
        $"{TemporaryUploadPrefix}{id:N}{TemporaryUploadExtension}";

    /// <summary>Whether a file name is exactly one this class generates, so no other file is ever cleared.</summary>
    private static bool IsTemporaryUploadName(string name) =>
        name.Length == TemporaryUploadName(Guid.Empty).Length &&
        Guid.TryParseExact(name.AsSpan(TemporaryUploadPrefix.Length, 32), "N", out var id) &&
        name.Equals(TemporaryUploadName(id), StringComparison.Ordinal);

    /// <summary>
    /// Clears temporary files left by a server that stopped in the middle of an upload. A folder is scanned at
    /// most once per <see cref="AbandonedUploadAge"/>, so a large batch does not list its folder for every file,
    /// and a failed cleanup never fails the upload.
    /// </summary>
    private void RemoveAbandonedUploads(string folder) {
        var now = DateTime.UtcNow;
        var oldest = now - AbandonedUploadAge;
        if (_uploadFoldersCleared.TryGetValue(folder, out var cleared) && cleared > oldest) {
            return;
        }

        _uploadFoldersCleared[folder] = now;
        try {
            foreach (var path in Directory.EnumerateFiles(
                folder, $"{TemporaryUploadPrefix}*{TemporaryUploadExtension}")) {
                if (IsTemporaryUploadName(Path.GetFileName(path)) && File.GetLastWriteTimeUtc(path) < oldest) {
                    TryDelete(path);
                }
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // The next cleanup of this folder tries again.
        }
    }

    private static IEnumerable<FileSystemInfo> SafeEnumerate(DirectoryInfo directory) {
        try {
            return directory.EnumerateFileSystemInfos();
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return [];
        }
    }

    private static FileSystemInfo GetExistingInfo(string path) {
        if (Directory.Exists(path)) {
            return new DirectoryInfo(path);
        }

        if (File.Exists(path)) {
            return new FileInfo(path);
        }

        throw new FileOperationException(ApiProblemCodes.NotFound, "Path was not found.");
    }

    private static FileEntry ToEntry(Guid rootId, string rootPath, FileSystemInfo info) {
        var isDirectory = info.Attributes.HasFlag(FileAttributes.Directory);
        var path = Relative(rootPath, info.FullName);
        long? size = isDirectory ? null : ((FileInfo)info).Length;
        var mime = isDirectory ? null : DetectMimeType(info.Name);
        return new FileEntry(
            rootId,
            path,
            info.Name,
            isDirectory ? FileEntryKind.Directory : FileEntryKind.File,
            size,
            mime,
            new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero));
    }

    private static string Relative(string rootPath, string absolutePath) =>
        Path.GetRelativePath(rootPath, absolutePath).Replace('\\', '/');

    private static string DetectMimeType(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch {
            ".jpg" or ".jpeg" => MediaContentTypes.ImageJpeg,
            ".png" => MediaContentTypes.ImagePng,
            ".gif" => MediaContentTypes.ImageGif,
            ".webp" => MediaContentTypes.ImageWebp,
            ".avif" => MediaContentTypes.ImageAvif,
            ".mp4" or ".m4v" => MediaContentTypes.VideoMp4,
            ".webm" => MediaContentTypes.VideoWebm,
            ".mp3" => MediaContentTypes.AudioMpeg,
            ".m4a" or ".m4b" => MediaContentTypes.AudioMp4,
            ".flac" => MediaContentTypes.AudioFlac,
            ".wav" => MediaContentTypes.AudioWav,
            ".txt" or ".log" or ".md" => "text/plain",
            ".json" => "application/json",
            ".xml" => "application/xml",
            ".vtt" => MediaContentTypes.Vtt,
            ".srt" => "text/plain",
            _ => MediaContentTypes.OctetStream,
        };

    private static bool IsPreviewable(string? mimeType) =>
        mimeType is not null &&
        (mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ||
         mimeType.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ||
         mimeType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) ||
         mimeType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
         mimeType is "application/json" or "application/xml");

    internal static void EnsureNoSymlinkAncestor(ResolvedFilePath path) {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Root.Path));
        var current = Path.GetFullPath(path.AbsolutePath);
        var probe = Directory.Exists(current) || File.Exists(current)
            ? current
            : Path.GetDirectoryName(current);

        while (!string.IsNullOrWhiteSpace(probe)) {
            var trimmed = Path.TrimEndingDirectorySeparator(probe);
            if (!FileSystemPathComparison.IsSameOrDescendant(root, trimmed)) {
                break;
            }

            if ((Directory.Exists(trimmed) || File.Exists(trimmed)) &&
                File.GetAttributes(trimmed).HasFlag(FileAttributes.ReparsePoint)) {
                throw new FileOperationException(ApiProblemCodes.InvalidPath, "Filesystem operations cannot traverse symlinks.");
            }

            if (FileSystemPathComparison.Equals(trimmed, root)) {
                break;
            }

            probe = Path.GetDirectoryName(trimmed);
        }
    }
}
