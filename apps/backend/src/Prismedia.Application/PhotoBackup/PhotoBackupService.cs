using Prismedia.Application.Files;
using Prismedia.Application.Security;
using Prismedia.Contracts.Files;
using Prismedia.Contracts.PhotoBackup;
using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.PhotoBackup;

/// <summary>
/// Receives a device's photos into one folder of an image library. Each device backs up to its own
/// folder, which the gallery scan presents as a gallery. Backups only ever add files.
/// </summary>
public sealed class PhotoBackupService(
    IFilesPersistence persistence,
    IPhotoBackupStorage storage,
    FilesService files,
    ICurrentUserContext user,
    IPhotoBackupLog log,
    TimeProvider time) {
    /// <summary>Lists the libraries this user can back photos up to.</summary>
    public async Task<PhotoBackupLibrariesResponse> ListLibrariesAsync(bool hideNsfw, CancellationToken cancellationToken) {
        var allowed = await user.GetAllowedLibraryRootIdsAsync(cancellationToken);
        var roots = await persistence.ListRootsAsync(cancellationToken);
        return new PhotoBackupLibrariesResponse(roots
            .Where(root => CanReceivePhotos(root, allowed, hideNsfw))
            .OrderBy(root => root.Label, StringComparer.OrdinalIgnoreCase)
            .Select(root => new PhotoBackupLibrary(root.Id, root.Label))
            .ToArray());
    }

    /// <summary>Lists the folders directly inside a library path.</summary>
    public async Task<PhotoBackupFoldersResponse> ListFoldersAsync(
        Guid rootId, string? path, bool hideNsfw, CancellationToken cancellationToken) {
        await RequireLibraryAsync(rootId, hideNsfw, cancellationToken);
        var children = await files.ListChildrenAsync(new FileChildrenRequest(rootId, path), hideNsfw, cancellationToken);
        return new PhotoBackupFoldersResponse(rootId, children.Path, children.Entries
            .Where(entry => entry.Kind == FileEntryKind.Directory && !entry.Excluded)
            .Select(entry => new PhotoBackupFolder(entry.Path, entry.Name))
            .ToArray());
    }

    /// <summary>
    /// Creates a device's folder. An existing folder is a conflict, so two devices with the same name
    /// never share one by accident.
    /// </summary>
    public async Task<PhotoBackupFolder> CreateFolderAsync(
        PhotoBackupFolderCreateRequest request, bool hideNsfw, CancellationToken cancellationToken) {
        await RequireLibraryAsync(request.RootId, hideNsfw, cancellationToken);
        var name = request.Name.Trim();
        if (name.StartsWith('.')) {
            throw new FileOperationException(ApiProblemCodes.InvalidPath, "Folder names cannot start with a period.");
        }

        await files.CreateFolderAsync(
            new FileCreateFolderRequest(request.RootId, request.ParentPath, name), hideNsfw, cancellationToken);
        var folder = await files.ResolveAsync(
            request.RootId, $"{request.ParentPath}/{name}", hideNsfw, cancellationToken);
        await log.RecordAsync(request.RootId, folder.RelativePath, backedUpAt: null, cancellationToken);
        return new PhotoBackupFolder(folder.RelativePath, name);
    }

    /// <summary>Looks for an identical photo so a device can skip uploading it again.</summary>
    public async Task<PhotoBackupMatchResponse> MatchAsync(
        PhotoBackupMatchRequest request, bool hideNsfw, CancellationToken cancellationToken) {
        var folder = await RequireFolderAsync(request.RootId, request.Folder, hideNsfw, cancellationToken);
        var found = await storage.FindAsync(
            folder, RequirePhotoName(request.Name), request.SizeBytes, request.Sha256, cancellationToken);
        if (found is null) {
            return new PhotoBackupMatchResponse(null);
        }

        await log.RecordAsync(request.RootId, folder.RelativePath, time.GetUtcNow(), cancellationToken);
        return new PhotoBackupMatchResponse($"{folder.RelativePath}/{found}");
    }

    /// <summary>Stores one photo and queues it for the gallery.</summary>
    public async Task<PhotoBackupFile> StoreAsync(
        Guid rootId,
        string folderPath,
        IncomingPhoto photo,
        Stream content,
        bool hideNsfw,
        CancellationToken cancellationToken) {
        var folder = await RequireFolderAsync(rootId, folderPath, hideNsfw, cancellationToken);
        var stored = await storage.StoreAsync(
            folder, photo with { Name = RequirePhotoName(photo.Name) }, content, cancellationToken);
        if (!stored.AlreadyStored) {
            await files.QueueChangedScansAsync(
                folder.Root, [Path.Combine(folder.AbsolutePath, stored.FileName)], cancellationToken);
        }

        await log.RecordAsync(rootId, folder.RelativePath, time.GetUtcNow(), cancellationToken);
        return new PhotoBackupFile($"{folder.RelativePath}/{stored.FileName}", stored.AlreadyStored);
    }

    private async Task<ResolvedFilePath> RequireFolderAsync(
        Guid rootId, string? path, bool hideNsfw, CancellationToken cancellationToken) {
        await RequireLibraryAsync(rootId, hideNsfw, cancellationToken);
        var folder = await files.ResolveAsync(rootId, path, hideNsfw, cancellationToken);
        if (string.IsNullOrWhiteSpace(folder.RelativePath)) {
            throw new FileOperationException(ApiProblemCodes.InvalidPath, "Photos are backed up to a folder inside a library.");
        }

        await files.EnsureVisiblePathAsync(folder, hideNsfw, cancellationToken);
        return folder;
    }

    private async Task RequireLibraryAsync(Guid rootId, bool hideNsfw, CancellationToken cancellationToken) {
        var allowed = await user.GetAllowedLibraryRootIdsAsync(cancellationToken);
        var root = await persistence.GetRootAsync(rootId, cancellationToken);
        if (root is null || !CanReceivePhotos(root, allowed, hideNsfw)) {
            throw new FileOperationException(ApiProblemCodes.RootNotFound, "This library cannot receive photos.");
        }
    }

    /// <summary>Folders become galleries only in an enabled image library that scans its subfolders.</summary>
    private static bool CanReceivePhotos(FileLibraryRoot root, IReadOnlySet<Guid>? allowed, bool hideNsfw) =>
        root is { Enabled: true, ScanImages: true, Recursive: true, IsReadOnly: false } &&
        (allowed is null || allowed.Contains(root.Id)) &&
        (!hideNsfw || !root.IsNsfw);

    private static string RequirePhotoName(string name) {
        var trimmed = name.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('.') || trimmed.Contains('/') || trimmed.Contains('\\') ||
            trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) {
            throw new FileOperationException(ApiProblemCodes.InvalidPath, "Photo names must be plain file names.");
        }

        var extension = Path.GetExtension(trimmed);
        if (!SupportedExtensions.Image.Contains(extension) && !SupportedExtensions.CameraRaw.Contains(extension)) {
            throw new FileOperationException(ApiProblemCodes.InvalidUpload, $"'{extension}' files cannot be backed up.");
        }

        return trimmed;
    }
}
