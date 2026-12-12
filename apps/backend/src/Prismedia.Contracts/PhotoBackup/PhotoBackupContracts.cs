namespace Prismedia.Contracts.PhotoBackup;

/// <summary>A library that can receive backed-up photos.</summary>
/// <param name="Id">Library root identifier.</param>
/// <param name="Label">User-facing library label.</param>
public sealed record PhotoBackupLibrary(Guid Id, string Label);

/// <summary>Libraries the signed-in user can back photos up to.</summary>
/// <param name="Libraries">Writable image libraries, ordered by label.</param>
public sealed record PhotoBackupLibrariesResponse(IReadOnlyList<PhotoBackupLibrary> Libraries);

/// <summary>A folder that can hold a device's photos.</summary>
/// <param name="Path">Library-relative path.</param>
/// <param name="Name">Folder name, which is also its gallery title.</param>
public sealed record PhotoBackupFolder(string Path, string Name);

/// <summary>Folders directly inside one library path.</summary>
/// <param name="RootId">Library root identifier.</param>
/// <param name="Path">Library-relative path that was listed; empty for the library itself.</param>
/// <param name="Folders">Child folders, ordered by name.</param>
public sealed record PhotoBackupFoldersResponse(Guid RootId, string Path, IReadOnlyList<PhotoBackupFolder> Folders);

/// <summary>Request to create a device's backup folder.</summary>
/// <param name="RootId">Library root identifier.</param>
/// <param name="ParentPath">Library-relative parent path; empty for the library itself.</param>
/// <param name="Name">New folder name, normally the device's name.</param>
public sealed record PhotoBackupFolderCreateRequest(Guid RootId, string? ParentPath, string Name);

/// <summary>Asks whether a photo is already stored in a backup folder.</summary>
/// <param name="RootId">Library root identifier.</param>
/// <param name="Folder">Library-relative backup folder.</param>
/// <param name="Name">Original file name.</param>
/// <param name="SizeBytes">File size.</param>
/// <param name="Sha256">SHA-256 of the file content as hexadecimal text.</param>
public sealed record PhotoBackupMatchRequest(Guid RootId, string Folder, string Name, long SizeBytes, string Sha256);

/// <summary>Result of looking for an already stored photo.</summary>
/// <param name="Path">Library-relative path of the identical stored file, or null when it must be uploaded.</param>
public sealed record PhotoBackupMatchResponse(string? Path);

/// <summary>A photo stored by a backup.</summary>
/// <param name="Path">Library-relative path of the stored file.</param>
/// <param name="AlreadyStored">Whether an identical file was already there and nothing was written.</param>
public sealed record PhotoBackupFile(string Path, bool AlreadyStored);
