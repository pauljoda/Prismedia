using Microsoft.EntityFrameworkCore;
using Npgsql;
using Prismedia.Application.Entities;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Media.Persistence;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// PostgreSQL regressions for library roots that scan at the same moment and name the same new
/// person, studio, and tag. The in-memory provider has no transactions or advisory locks.
/// </summary>
public sealed class ScanTaxonomyConcurrencyPostgresTests {
    [Theory]
    [Trait("Category", "PostgreSQL")]
    [InlineData(EntityKind.Video, EntityKind.Video)]
    [InlineData(EntityKind.Video, EntityKind.Book)]
    [InlineData(EntityKind.Book, EntityKind.Book)]
    public async Task SimultaneousScansShareEachNewTaxonomyEntity(EntityKind firstKind, EntityKind secondKind) {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        await using (var seed = database.CreateContext()) {
            var now = DateTimeOffset.UtcNow;
            seed.Entities.AddRange(
                new EntityRow { Id = firstId, KindCode = firstKind.ToCode(), Title = "First", CreatedAt = now, UpdatedAt = now },
                new EntityRow { Id = secondId, KindCode = secondKind.ToCode(), Title = "Second", CreatedAt = now, UpdatedAt = now });
            await seed.SaveChangesAsync();
        }

        await using var firstDb = database.CreateContext();
        await using var secondDb = database.CreateContext();
        var pause = new PausedLease(firstDb);

        // The first scan has looked up every name and is about to save when the second one starts.
        var first = ApplyAsync(new(firstDb, lifecycle: pause), firstKind, firstId, "Ada Actor", "North Studio", "Noir");
        await pause.Reached.WaitAsync(TimeSpan.FromSeconds(30));
        var second = ApplyAsync(new(secondDb), secondKind, secondId, "ada actor", "NORTH STUDIO", "noir");
        try {
            await WaitUntilFinishedOrBlockedAsync(database, second);
        } finally {
            pause.Release();
        }
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(30));

        await using var check = database.CreateContext();
        foreach (var (kind, relationship) in new[] {
            (EntityKind.Person, RelationshipKind.Cast),
            (EntityKind.Studio, RelationshipKind.Studio),
            (EntityKind.Tag, RelationshipKind.Tags)
        }) {
            var kindCode = kind.ToCode();
            var relationshipCode = relationship.ToCode();
            var entity = Assert.Single(await check.Entities.Where(row => row.KindCode == kindCode).ToArrayAsync());
            var linkedIds = await check.EntityRelationshipLinks
                .Where(row => row.RelationshipCode == relationshipCode && row.TargetEntityId == entity.Id)
                .Select(row => row.EntityId)
                .ToArrayAsync();
            Assert.Equal(new[] { firstId, secondId }.Order(), linkedIds.Order());
        }
    }

    private static Task ApplyAsync(
        LibraryScanPersistenceService scan, EntityKind kind, Guid id, string person, string studio, string tag) =>
        kind == EntityKind.Video
            ? scan.ApplyVideoSidecarMetadataBatchAsync(
                [new(id, new VideoSidecarMetadata { Performers = [person], Studio = studio, Tags = [tag] }, "Fallback", false)],
                CancellationToken.None)
            : scan.ApplyComicInfoMetadataAsync(
                id,
                new ComicInfoMetadata { Creators = [person], Publisher = studio, Tags = [tag] },
                markNsfw: false,
                CancellationToken.None);

    private static async Task WaitUntilFinishedOrBlockedAsync(PostgresTestDatabase database, Task scan) {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var connection = await database.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1 FROM pg_locks
                WHERE locktype = 'advisory' AND NOT granted
                  AND database = (SELECT oid FROM pg_database WHERE datname = current_database()))
            """,
            connection);
        while (!scan.IsCompleted && !(bool)(await command.ExecuteScalarAsync(timeout.Token))!) {
            await Task.Delay(20, timeout.Token);
        }
    }

    /// <summary>Holds the first scan at its save boundary, after its lookups and before its commit.</summary>
    private sealed class PausedLease(PrismediaDbContext db) : IEntityLifecycleMutationLease {
        private readonly EfEntityLifecycleMutationLease _inner = new(db, new EfEntityHierarchyReader(db));
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reached => _reached.Task;

        public void Release() => _released.TrySetResult();

        public Task<bool> ExecuteAsync(
            Guid entityId, Func<CancellationToken, Task> mutation, CancellationToken cancellationToken) =>
            ExecuteManyAsync([entityId], mutation, cancellationToken);

        public async Task<bool> ExecuteManyAsync(
            IReadOnlyCollection<Guid> entityIds,
            Func<CancellationToken, Task> mutation,
            CancellationToken cancellationToken) {
            _reached.TrySetResult();
            await _released.Task.WaitAsync(cancellationToken);
            return await _inner.ExecuteManyAsync(entityIds, mutation, cancellationToken);
        }
    }
}
