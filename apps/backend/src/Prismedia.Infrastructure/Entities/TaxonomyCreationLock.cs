using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Entities;

/// <summary>
/// Serializes find-or-create of name-matched taxonomy (people, studios, tags) across API and worker
/// processes, so jobs that discover the same new name together share one Entity.
/// </summary>
internal static class TaxonomyCreationLock {
    private const int LockNamespace = 0x54415843;

    // Names share a fixed set of locks: a long series can credit thousands of new people, and one lock per
    // name could exhaust PostgreSQL's shared lock table. Two different names in one slot only wait briefly.
    private const int LockSlots = 512;

    // A large Identify apply can hold names longer than the default 30-second command timeout, and waiting
    // for it is better than failing the scan behind it.
    private static readonly TimeSpan WaitLimit = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Locks the names that have no Entity yet until the surrounding transaction ends. Call it once per
    /// unit of work, before looking names up and before taking Entity lifecycle rows, then create and link
    /// the missing Entities inside the returned transaction. Lookups made after this call see whatever a
    /// previous lock holder committed.
    /// </summary>
    /// <param name="db">Context that will look up and create the Entities.</param>
    /// <param name="names">Kind codes and titles the unit of work refers to. Blank titles are ignored.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// A transaction the caller must commit, or null when every name already exists, the caller already owns
    /// a transaction, or the store is not relational.
    /// </returns>
    internal static async Task<IDbContextTransaction?> AcquireForMissingAsync(
        PrismediaDbContext db,
        IEnumerable<(string KindCode, string? Title)> names,
        CancellationToken cancellationToken) {
        if (!db.Database.IsRelational()) {
            return null;
        }

        var missing = new List<string>();
        foreach (var group in names
            .Where(name => !string.IsNullOrWhiteSpace(name.Title))
            .GroupBy(name => name.KindCode, name => name.Title!.Trim().ToLowerInvariant())) {
            var kindCode = group.Key;
            var titles = group.Distinct().ToArray();
            var existing = await db.Entities.AsNoTracking()
                .Where(row => row.KindCode == kindCode && titles.Contains(row.Title.ToLower()))
                .Select(row => row.Title)
                .ToArrayAsync(cancellationToken);
            missing.AddRange(titles
                .Except(existing.Select(title => title.ToLowerInvariant()))
                .Select(title => $"{kindCode}:{title}"));
        }
        if (missing.Count == 0) {
            return null;
        }

        var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        var commandTimeout = db.Database.GetCommandTimeout();
        try {
            db.Database.SetCommandTimeout(WaitLimit);
            // Every caller locks in ascending slot order, so overlapping name sets wait instead of deadlocking.
            var keys = missing.ToArray();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                SELECT pg_advisory_xact_lock({LockNamespace}, ordered.slot)
                FROM (
                    SELECT DISTINCT (hashtext(name) & {LockSlots - 1}) AS slot
                    FROM unnest({keys}) AS name
                    ORDER BY slot
                ) AS ordered
                """,
                cancellationToken);
            return transaction;
        } catch {
            if (transaction is not null) {
                await transaction.DisposeAsync();
            }
            throw;
        } finally {
            db.Database.SetCommandTimeout(commandTimeout);
        }
    }
}
