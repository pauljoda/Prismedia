using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Files;
using Prismedia.Application.Jobs.Scanning;
using Prismedia.Application.Security;
using Prismedia.Contracts.Files;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Files;

/// <summary>Checks root accessibility against the last scan snapshot without reconciling or modifying files.</summary>
public sealed class EfAttentionStorageReader(PrismediaDbContext db, ICurrentUserContext user) : IAttentionStorageReader {
    /// <inheritdoc />
    public async Task<IReadOnlyList<AttentionStorageIssue>> ListAsync(bool hideNsfw, CancellationToken cancellationToken) {
        if (!user.IsAuthenticated || !user.IsAdmin) return [];
        var roots = db.LibraryRoots.AsNoTracking().Where(root => root.Enabled);
        if (hideNsfw || !user.AllowNsfw) roots = roots.Where(root => !root.IsNsfw);
        if (await user.GetAllowedLibraryRootIdsAsync(cancellationToken) is { } allowed) {
            var ids = allowed.ToArray();
            roots = roots.Where(root => ids.Contains(root.Id));
        }

        var visible = await roots.OrderBy(root => root.Label).ThenBy(root => root.Id)
            .Select(root => new { root.Id, root.Label, root.Path })
            .ToArrayAsync(cancellationToken);
        // Consult only held snapshot rows for populated folders. No recursive disk walk on page load.
        var visibleIds = visible.Select(root => root.Id).ToArray();
        var holds = await db.ScannedFiles.AsNoTracking()
            .Where(file => file.StorageHold && !file.RemovalApproved && visibleIds.Contains(file.LibraryRootId))
            .GroupBy(file => file.LibraryRootId)
            .Select(group => new { Id = group.Key, Count = group.Select(file => file.Path).Distinct().Count() })
            .ToDictionaryAsync(group => group.Id, group => group.Count, cancellationToken);
        var warnings = new List<AttentionStorageIssue>();
        foreach (var root in visible) {
            cancellationToken.ThrowIfCancellationRequested();
            var empty = LibraryRootContents.IsEmptyIfReachable(root.Path);
            if (empty == false && !holds.ContainsKey(root.Id)) continue;

            // A label can default to the raw folder path. Never send paths or OS error details.
            var label = root.Label.Trim();
            if (label.Length == 0 || label.Contains('/') || label.Contains('\\')) label = "Library";
            warnings.Add(new AttentionStorageIssue(root.Id, label, holds.GetValueOrDefault(root.Id),
                Empty: empty == true, Partial: empty == false));
        }
        if (warnings.Count == 0) return [];

        // A file can appear in several scan kinds. Keep paths inside the database and only
        // aggregate for the affected roots, leaving healthy libraries out of the count query.
        var affected = warnings.Where(issue => !issue.Partial).Select(issue => issue.LibraryRootId).ToArray();
        if (affected.Length == 0) return warnings;
        var counts = await db.ScannedFiles.AsNoTracking()
            .Where(file => affected.Contains(file.LibraryRootId))
            .GroupBy(file => file.LibraryRootId)
            .Select(group => new { Id = group.Key, Count = group.Select(file => file.Path).Distinct().Count() })
            .ToDictionaryAsync(group => group.Id, group => group.Count, cancellationToken);

        return warnings.Where(issue => !issue.Empty || counts.ContainsKey(issue.LibraryRootId))
            .Select(issue => issue.Partial ? issue : issue with { AffectedFiles = counts.GetValueOrDefault(issue.LibraryRootId) })
            .ToArray();
    }
}
