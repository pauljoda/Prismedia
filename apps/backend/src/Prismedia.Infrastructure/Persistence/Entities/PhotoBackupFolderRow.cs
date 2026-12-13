namespace Prismedia.Infrastructure.Persistence.Entities;

/// <summary>A library folder that a device backs its photos up to.</summary>
public sealed class PhotoBackupFolderRow {
    public Guid Id { get; set; }
    public Guid LibraryRootId { get; set; }

    /// <summary>Library-relative path.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Last time a photo was stored, or found to be stored already. Null until the first one.</summary>
    public DateTimeOffset? LastBackupAt { get; set; }
}
