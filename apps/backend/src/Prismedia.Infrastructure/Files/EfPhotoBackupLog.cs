using Microsoft.EntityFrameworkCore;
using Prismedia.Application.PhotoBackup;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Files;

/// <summary>EF Core adapter for the folders devices back up to.</summary>
public sealed class EfPhotoBackupLog(PrismediaDbContext db) : IPhotoBackupLog {
    /// <inheritdoc />
    public Task RecordAsync(Guid rootId, string path, DateTimeOffset? backedUpAt, CancellationToken cancellationToken) =>
        // A device uploads several photos at once, so the first ones may arrive together.
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO photo_backup_folders (id, library_root_id, path, last_backup_at)
            VALUES ({Guid.NewGuid()}, {rootId}, {path}, {backedUpAt})
            ON CONFLICT (library_root_id, path) DO UPDATE
            SET last_backup_at = GREATEST(photo_backup_folders.last_backup_at, EXCLUDED.last_backup_at)
            """, cancellationToken);
}
