using System.Security.Cryptography;
using Prismedia.Application.Files;
using Prismedia.Application.PhotoBackup;
using Prismedia.Contracts.System;

namespace Prismedia.Infrastructure.Files;

/// <summary>Local disk adapter for photo backups.</summary>
public sealed class LocalPhotoBackupStorage(ILibraryFileMutationGuard mutations) : IPhotoBackupStorage {
    private const string TemporaryPrefix = ".prismedia-backup-";
    private const string TemporaryExtension = ".part";
    private const int BufferBytes = 128 * 1024;
    private static readonly TimeSpan AbandonedUploadAge = TimeSpan.FromDays(1);

    /// <inheritdoc />
    public async Task<string?> FindAsync(
        ResolvedFilePath folder, string name, long sizeBytes, string sha256, CancellationToken cancellationToken) {
        RequireFolder(folder);
        foreach (var candidate in ExistingVersions(folder, name)) {
            if (await IsIdenticalAsync(candidate, sizeBytes, sha256, cancellationToken)) {
                return candidate.Name;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public async Task<StoredPhoto> StoreAsync(
        ResolvedFilePath folder, IncomingPhoto photo, Stream content, CancellationToken cancellationToken) {
        RequireFolder(folder);
        var temporary = Path.Combine(
            folder.AbsolutePath, $"{TemporaryPrefix}{Guid.NewGuid():N}{TemporaryExtension}");
        try {
            // A slow upload must not hold the shared mutation lease, so it is taken to open the hidden
            // temporary file and again to publish the finished one.
            FileStream output;
            await using (await mutations.EnterAsync([temporary], cancellationToken)) {
                RemoveAbandonedUploads(folder);
                output = new FileStream(
                    temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferBytes, useAsync: true);
            }

            long size;
            await using (output) {
                size = await ReceiveAsync(content, output, photo.Sha256, cancellationToken);
            }

            if (photo.CapturedAt is { } capturedAt) {
                File.SetLastWriteTimeUtc(temporary, capturedAt.UtcDateTime);
            }

            return await PublishAsync(folder, photo, temporary, size, cancellationToken);
        } catch (UnauthorizedAccessException) {
            throw new FileOperationException(
                ApiProblemCodes.ReadOnlyLibrary, "The server does not have permission to write to this folder.");
        } finally {
            File.Delete(temporary);
        }
    }

    private async Task<StoredPhoto> PublishAsync(
        ResolvedFilePath folder, IncomingPhoto photo, string temporary, long size, CancellationToken cancellationToken) {
        for (var version = 1; ; version++) {
            cancellationToken.ThrowIfCancellationRequested();
            var target = new FileInfo(Path.Combine(folder.AbsolutePath, VersionedName(photo.Name, version)));
            if (!target.Exists && !Directory.Exists(target.FullName)) {
                await using var protection = await mutations.EnterAsync([target.FullName], cancellationToken);
                try {
                    File.Move(temporary, target.FullName, overwrite: false);
                    return new StoredPhoto(target.Name, AlreadyStored: false);
                } catch (IOException) when (File.Exists(target.FullName)) {
                    // Another upload took the name first; compare with what it stored.
                    target.Refresh();
                }
            }

            if (target.Exists && await IsIdenticalAsync(target, size, photo.Sha256, cancellationToken)) {
                return new StoredPhoto(target.Name, AlreadyStored: true);
            }
        }
    }

    private static async Task<long> ReceiveAsync(
        Stream content, FileStream output, string expectedSha256, CancellationToken cancellationToken) {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[BufferBytes];
        long size = 0;
        int read;
        while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0) {
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            size += read;
        }

        if (size == 0 || !IsHash(hash.GetHashAndReset(), expectedSha256)) {
            throw new FileOperationException(ApiProblemCodes.InvalidUpload, "The photo did not arrive intact.");
        }

        // The device forgets the photo once this succeeds, so it must be on disk, not only in a cache.
        await output.FlushAsync(cancellationToken);
        output.Flush(flushToDisk: true);
        return size;
    }

    private static void RequireFolder(ResolvedFilePath folder) {
        if (!Directory.Exists(folder.AbsolutePath)) {
            throw new FileOperationException(ApiProblemCodes.NotFound, "The backup folder was not found.");
        }

        LocalManagedFileStorage.EnsureNoSymlinkAncestor(folder);
    }

    private static IEnumerable<FileInfo> ExistingVersions(ResolvedFilePath folder, string name) {
        for (var version = 1; ; version++) {
            var file = new FileInfo(Path.Combine(folder.AbsolutePath, VersionedName(name, version)));
            if (!file.Exists) {
                yield break;
            }

            yield return file;
        }
    }

    private static string VersionedName(string name, int version) => version == 1
        ? name
        : $"{Path.GetFileNameWithoutExtension(name)} ({version}){Path.GetExtension(name)}";

    private static async Task<bool> IsIdenticalAsync(
        FileInfo file, long sizeBytes, string sha256, CancellationToken cancellationToken) {
        if (file.Length != sizeBytes) {
            return false;
        }

        await using var stream = file.OpenRead();
        return IsHash(await SHA256.HashDataAsync(stream, cancellationToken), sha256);
    }

    private static bool IsHash(byte[] hash, string expected) =>
        Convert.ToHexString(hash).Equals(expected, StringComparison.OrdinalIgnoreCase);

    /// <summary>Clears partial files left by a server that stopped in the middle of an upload.</summary>
    private static void RemoveAbandonedUploads(ResolvedFilePath folder) {
        var oldest = DateTime.UtcNow - AbandonedUploadAge;
        foreach (var path in Directory.EnumerateFiles(folder.AbsolutePath, $"{TemporaryPrefix}*{TemporaryExtension}")) {
            if (File.GetLastWriteTimeUtc(path) < oldest) {
                File.Delete(path);
            }
        }
    }
}
