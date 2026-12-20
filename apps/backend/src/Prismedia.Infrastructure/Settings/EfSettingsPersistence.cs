using Microsoft.EntityFrameworkCore;
using Npgsql;
using Prismedia.Application.Settings;
using Prismedia.Application.Files;
using Prismedia.Contracts.Settings;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Media.Persistence;
using Prismedia.Infrastructure.Files;
using Prismedia.Infrastructure.Acquisition;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Settings;

/// <summary>
/// EF Core adapter for <see cref="ISettingsPersistence"/>. Stores app-setting overrides
/// as raw JSON in <c>app_settings</c> and owns row ↔ contract translation for watched
/// library roots.
/// </summary>
public sealed class EfSettingsPersistence : ISettingsPersistence {
    private const string LibraryRootPathUniqueIndex = "IX_library_roots_path";

    private readonly PrismediaDbContext _db;

    public EfSettingsPersistence(PrismediaDbContext db) {
        _db = db;
    }

    public async Task<IReadOnlyDictionary<string, string>> LoadSettingOverridesAsync(CancellationToken cancellationToken) =>
        await _db.AppSettings
            .AsNoTracking()
            .ToDictionaryAsync(row => row.Key, row => row.ValueJson, StringComparer.Ordinal, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, string>> LoadCurrentOverridesAsync(string[] keys, CancellationToken cancellationToken) =>
        await _db.AppSettings.AsNoTracking().Where(row => keys.Contains(row.Key))
            .ToDictionaryAsync(row => row.Key, row => row.ValueJson, StringComparer.Ordinal, cancellationToken);

    public async Task SaveSettingOverrideAsync(string key, string valueJson, CancellationToken cancellationToken) {
        var now = DateTimeOffset.UtcNow;
        var row = await _db.AppSettings.FindAsync([key], cancellationToken);
        if (row is null) {
            _db.AppSettings.Add(new AppSettingRow {
                Key = key,
                ValueJson = valueJson,
                CreatedAt = now,
                UpdatedAt = now,
            });
        } else {
            row.ValueJson = valueJson;
            row.UpdatedAt = now;
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task SaveSettingOverridesAsync(
        IReadOnlyDictionary<string, string> values,
        CancellationToken cancellationToken) {
        await ReplaceSettingOverridesAsync(values, [], cancellationToken);
    }

    public async Task ReplaceSettingOverridesAsync(
        IReadOnlyDictionary<string, string> upserts,
        IReadOnlyCollection<string> deletes,
        CancellationToken cancellationToken) {
        var deleteKeys = deletes
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .ToHashSet(StringComparer.Ordinal);
        var keys = upserts.Keys.Concat(deleteKeys).Distinct(StringComparer.Ordinal).ToArray();
        if (keys.Length == 0) {
            return;
        }

        var existing = await _db.AppSettings
            .Where(row => keys.Contains(row.Key))
            .ToDictionaryAsync(row => row.Key, StringComparer.Ordinal, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        foreach (var key in deleteKeys.Where(key => !upserts.ContainsKey(key))) {
            if (existing.TryGetValue(key, out var row)) {
                _db.AppSettings.Remove(row);
            }
        }

        foreach (var (key, valueJson) in upserts) {
            if (existing.TryGetValue(key, out var row)) {
                row.ValueJson = valueJson;
                row.UpdatedAt = now;
            } else {
                _db.AppSettings.Add(new AppSettingRow {
                    Key = key,
                    ValueJson = valueJson,
                    CreatedAt = now,
                    UpdatedAt = now,
                });
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteSettingOverrideAsync(string key, CancellationToken cancellationToken) {
        var row = await _db.AppSettings.FindAsync([key], cancellationToken);
        if (row is null) {
            return;
        }

        _db.AppSettings.Remove(row);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<LibraryRoot>> ListLibraryRootsAsync(CancellationToken cancellationToken) {
        var rows = await (from root in _db.LibraryRoots.AsNoTracking()
                          join mount in _db.ExternalLibraryMounts.AsNoTracking() on root.Id equals mount.LibraryRootId into mounts
                          from mount in mounts.DefaultIfEmpty()
                          join connection in _db.IntegrationConnections.AsNoTracking() on mount.ConnectionId equals connection.Id into connections
                          from connection in connections.DefaultIfEmpty()
                          orderby root.Label, root.Path
                          select new { Root = root, Mount = mount, Connection = connection }).ToArrayAsync(cancellationToken);
        return rows.Select(row => ToContract(row.Root, row.Mount is not null, ToOrigin(row.Mount, row.Connection))).ToArray();
    }

    public async Task<LibraryRoot?> GetLibraryRootAsync(Guid id, CancellationToken cancellationToken) {
        var result = await (from root in _db.LibraryRoots.AsNoTracking()
                            join mount in _db.ExternalLibraryMounts.AsNoTracking() on root.Id equals mount.LibraryRootId into mounts
                            from mount in mounts.DefaultIfEmpty()
                            join connection in _db.IntegrationConnections.AsNoTracking() on mount.ConnectionId equals connection.Id into connections
                            from connection in connections.DefaultIfEmpty()
                            where root.Id == id
                            select new { Root = root, Mount = mount, Connection = connection }).FirstOrDefaultAsync(cancellationToken);
        return result is null ? null : ToContract(result.Root, result.Mount is not null, ToOrigin(result.Mount, result.Connection));
    }

    public async Task<LibraryRoot> AddLibraryRootAsync(LibraryRoot state, CancellationToken cancellationToken) {
        await using var transaction = await LibraryRootConfigurationLease.AcquireAsync(_db, cancellationToken);
        await RequireOrdinaryPathAsync(state.Path, cancellationToken);
        var row = new LibraryRootRow {
            Id = state.Id,
            Path = state.Path,
            Label = state.Label,
            Enabled = state.Enabled,
            Recursive = state.Recursive,
            ScanVideos = state.ScanVideos,
            ScanImages = state.ScanImages,
            ScanAudio = state.ScanAudio,
            ScanBooks = state.ScanBooks,
            IsNsfw = state.IsNsfw,
            AutoIdentify = state.AutoIdentify,
            LastScannedAt = state.LastScannedAt,
            CreatedByUserId = state.CreatedByUserId,
            CreatedAt = state.CreatedAt,
            UpdatedAt = state.UpdatedAt,
        };

        _db.LibraryRoots.Add(row);
        await SaveLibraryRootChangesAsync(state.Path, cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return ToContract(row, false);
    }

    /// <summary>
    /// Identifies the PostgreSQL unique violation owned by the watched-root path invariant.
    /// </summary>
    internal static bool IsLibraryRootPathConstraintViolation(string? sqlState, string? constraintName) =>
        sqlState == PostgresErrorCodes.UniqueViolation &&
        constraintName == LibraryRootPathUniqueIndex;

    private async Task SaveLibraryRootChangesAsync(string path, CancellationToken cancellationToken) {
        try {
            await _db.SaveChangesAsync(cancellationToken);
        } catch (DbUpdateException exception) when (
            exception.InnerException is PostgresException postgresException &&
            IsLibraryRootPathConstraintViolation(postgresException.SqlState, postgresException.ConstraintName)) {
            throw new LibraryRootPathConflictException(path, exception);
        }
    }

    public async Task<LibraryRoot> SaveLibraryRootAsync(LibraryRoot state, CancellationToken cancellationToken) {
        await using var transaction = await LibraryRootConfigurationLease.AcquireAsync(_db, cancellationToken);
        var isReadOnly = await IsReadOnlyAsync(state.Id, cancellationToken);
        var row = await _db.LibraryRoots.FindAsync([state.Id], cancellationToken)
            ?? throw new InvalidOperationException($"Library root '{state.Id}' was not found.");

        if (isReadOnly && !FileSystemPathComparison.Comparer.Equals(row.Path, state.Path))
            throw new ReadOnlyLibraryException("An externally managed library path cannot be changed. Disable scanning to pause this library.");
        if (!isReadOnly) await RequireOrdinaryPathAsync(state.Path, cancellationToken);
        row.Path = state.Path;
        row.Label = state.Label;
        row.Enabled = state.Enabled;
        row.Recursive = state.Recursive;
        row.ScanVideos = state.ScanVideos;
        row.ScanImages = state.ScanImages;
        row.ScanAudio = state.ScanAudio;
        row.ScanBooks = state.ScanBooks;
        row.IsNsfw = state.IsNsfw;
        row.AutoIdentify = state.AutoIdentify;
        row.LastScannedAt = state.LastScannedAt;
        row.UpdatedAt = state.UpdatedAt;

        await SaveLibraryRootChangesAsync(state.Path, cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return ToContract(row, isReadOnly);
    }

    public async Task<bool> DeleteLibraryRootAsync(Guid id, CancellationToken cancellationToken) {
        await using var transaction = await LibraryRootConfigurationLease.AcquireAsync(_db, cancellationToken);
        if (await IsReadOnlyAsync(id, cancellationToken))
            throw new ReadOnlyLibraryException("This root protects an externally managed library. Disable scanning to pause it without removing file protection.");
        var deleted = await DeleteLibraryRootCoreAsync(id, cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return deleted;
    }

    private async Task<bool> DeleteLibraryRootCoreAsync(Guid id, CancellationToken cancellationToken) {
        var row = await _db.LibraryRoots.FindAsync([id], cancellationToken);
        if (row is null) {
            return false;
        }

        await DeleteEntitiesForLibraryRootAsync(row, cancellationToken);
        _db.LibraryRoots.Remove(row);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task DeleteEntitiesForLibraryRootAsync(LibraryRootRow root, CancellationToken cancellationToken) {
        var entityIds = new HashSet<Guid>();

        var rootedEntities = await _db.EntityLibraryRoots.AsNoTracking()
            .Where(detail => detail.LibraryRootId == root.Id)
            .Select(detail => detail.EntityId)
            .ToArrayAsync(cancellationToken);
        foreach (var entityId in rootedEntities) {
            entityIds.Add(entityId);
        }

        if (!string.IsNullOrWhiteSpace(root.Path)) {
            var fileSources = await _db.EntityFiles.AsNoTracking()
                .Where(file => file.Role == EntityFileRole.Source)
                .Select(file => new { file.EntityId, file.Path })
                .ToArrayAsync(cancellationToken);
            var folderSources = await _db.EntitySources.AsNoTracking()
                .Where(source => source.Code == EntitySourceCode.Folder.ToCode())
                .Select(source => new { source.EntityId, Path = source.Value })
                .ToArrayAsync(cancellationToken);
            foreach (var source in fileSources.Concat(folderSources)
                .Where(source => LibraryScanPathRules.IsPathUnderRoot(source.Path, root.Path))) {
                entityIds.Add(source.EntityId);
            }
        }

        if (entityIds.Count > 0) {
            var childrenByParentId = await LoadChildrenByParentIdAsync(cancellationToken);
            var pending = new Queue<Guid>(entityIds);
            while (pending.Count > 0) {
                var parentId = pending.Dequeue();
                if (!childrenByParentId.TryGetValue(parentId, out var childIds)) {
                    continue;
                }

                foreach (var childId in childIds) {
                    if (entityIds.Add(childId)) {
                        pending.Enqueue(childId);
                    }
                }
            }
        }

        if (entityIds.Count > 0) {
            var entities = await _db.Entities
                .Where(entity => entityIds.Contains(entity.Id))
                .ToArrayAsync(cancellationToken);
            _db.Entities.RemoveRange(entities);
            await _db.SaveChangesAsync(cancellationToken);
        }

        await RemoveOrphanMediaContainersAsync(cancellationToken);
    }

    private async Task RemoveOrphanMediaContainersAsync(CancellationToken cancellationToken) =>
        _ = await DerivedEntityContainerPruner.PruneAsync(
            _db,
            async token => { await _db.SaveChangesAsync(token); },
            cancellationToken);

    private async Task<Dictionary<Guid, Guid[]>> LoadChildrenByParentIdAsync(CancellationToken cancellationToken) {
        var childRows = await _db.Entities.AsNoTracking()
            .Where(entity => entity.ParentEntityId != null)
            .Select(entity => new { entity.Id, ParentEntityId = entity.ParentEntityId!.Value })
            .ToArrayAsync(cancellationToken);
        return childRows
            .GroupBy(entity => entity.ParentEntityId)
            .ToDictionary(group => group.Key, group => group.Select(entity => entity.Id).ToArray());
    }

    private Task<bool> IsReadOnlyAsync(Guid id, CancellationToken token) =>
        _db.ExternalLibraryMounts.AnyAsync(mount => mount.LibraryRootId == id, token);

    private async Task RequireOrdinaryPathAsync(string path, CancellationToken token) {
        if (await ExternalLibraryBoundaryPaths.OverlapsAsync(_db, path, token))
            throw new ReadOnlyLibraryException("This path overlaps an externally managed library. Use its existing read-only root.");
    }

    private static ExternalLibraryOrigin? ToOrigin(ExternalLibraryMountRow? mount, IntegrationConnectionRow? connection) =>
        mount is null || connection is null ? null : new(connection.Id, connection.Name, connection.PluginId,
            mount.RemoteRootId, mount.RemotePath, connection.BaseUrl);

    private static LibraryRoot ToContract(LibraryRootRow row, bool isReadOnly, ExternalLibraryOrigin? externalOrigin = null) =>
        new(
            row.Id,
            row.Path,
            row.Label,
            row.Enabled,
            row.Recursive,
            row.ScanVideos,
            row.ScanImages,
            row.ScanAudio,
            row.ScanBooks,
            row.IsNsfw,
            row.LastScannedAt,
            row.CreatedAt,
            row.UpdatedAt,
            row.AutoIdentify,
            row.CreatedByUserId, IsReadOnly: isReadOnly, ExternalOrigin: externalOrigin);
}
