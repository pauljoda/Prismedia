using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Exercises the real lifecycle locks, row versions, rollup triggers and persistent undo receipts.</summary>
[Trait("Category", "PostgreSQL")]
public sealed class BulkEditPostgresTests {
    [Fact]
    public async Task ConcurrentRetriesAndUndoRestoreOnlyActualChangesIncludingOriginalTagOrderAndMetadata() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var movie = Seed(db);
        var keep = Add(db, EntityKind.Tag);
        var remove = Add(db, EntityKind.Tag);
        var add = Add(db, EntityKind.Tag);
        var absent = Add(db, EntityKind.Tag);
        var studio = Add(db, EntityKind.Studio);
        db.EntityRelationshipLinks.AddRange(Link(movie, keep, 2), Link(movie, remove, 5), Link(movie, studio, 3));
        db.UserEntityStates.Add(new UserEntityStateRow {
            UserId = TestUserContext.UserId, EntityId = movie.Id, IsFavorite = true, RatingValue = 4
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var original = await Links(db);
        var store = Store(db);
        var preview = new PreviewBulkEditRequest([movie.Id], [keep.Id, add.Id], [remove.Id, absent.Id], true);
        var apply = await Prepare(store, preview);
        var undo = new UndoBulkEditRequest(apply.OperationId, movie.Id);
        async Task<BulkEditResult> Apply() {
            await using var session = database.CreateContext();
            return await Store(session).ApplyAsync(apply, false, default);
        }
        Assert.All(await Task.WhenAll(Apply(), Apply()), result => Assert.Equal(new BulkEditResult(true, false), result));
        Assert.Single(await db.BulkEditReceipts.ToArrayAsync());
        Assert.True(await db.Entities.Where(row => row.Id == movie.Id).Select(row => row.IsOrganized).SingleAsync());
        Assert.Equal(1, await References(db, add.Id));
        Assert.Equal(0, await References(db, remove.Id));
        Assert.False(Assert.Single((await store.PreviewAsync(preview, false, default)).Items).WillChange);
        Assert.True((await store.ApplyAsync(apply with { MarkOrganized = false }, false, default)).Skipped);
        Assert.True((await Store(db, Guid.NewGuid()).UndoAsync(undo, false, default)).Skipped);

        await using var second = database.CreateContext();
        var retry = Store(second);
        Assert.Equal(new BulkEditResult(true, false), await retry.UndoAsync(undo, false, default));
        Assert.Equal(new BulkEditResult(true, false), await store.UndoAsync(undo, false, default));
        Assert.True((await store.ApplyAsync(apply, false, default)).Skipped);
        Assert.Equal(original, await Links(db));
        Assert.False(await db.Entities.Where(row => row.Id == movie.Id).Select(row => row.IsOrganized).SingleAsync());
        Assert.Equal(0, await References(db, add.Id));
        Assert.Equal(1, await References(db, remove.Id));
        var opinion = await db.UserEntityStates.SingleAsync();
        Assert.True(opinion.IsFavorite);
        Assert.Equal(4, opinion.RatingValue);
        Assert.Equal(movie.Id, (await db.EntityFiles.SingleAsync()).EntityId);
    }

    [Fact]
    public async Task StalePreviewsDifferentInstructionsAndLaterChangesNeverOverwriteLibraryEdits() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var movie = Seed(db);
        var tag = Add(db, EntityKind.Tag);
        var later = Add(db, EntityKind.Tag);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var store = Store(db);
        var preview = new PreviewBulkEditRequest([movie.Id], [tag.Id], [], false);
        var stale = await Prepare(store, preview);
        Assert.True((await store.ApplyAsync(stale with { MarkOrganized = true }, false, default)).Skipped);
        Assert.True((await Store(db, Guid.NewGuid()).ApplyAsync(stale, false, default)).Skipped);
        await db.Entities.Where(row => row.Id == movie.Id).ExecuteUpdateAsync(update => update.SetProperty(row => row.IsOrganized, true));
        Assert.True((await store.ApplyAsync(stale, false, default)).Skipped);
        Assert.Empty(await db.BulkEditReceipts.ToArrayAsync());

        var fresh = await Prepare(store, preview);
        Assert.True((await store.ApplyAsync(fresh, false, default)).Changed);
        var undo = new UndoBulkEditRequest(fresh.OperationId, movie.Id);
        db.EntityRelationshipLinks.Add(Link(movie, later, 4));
        await db.SaveChangesAsync();
        Assert.True((await store.UndoAsync(undo, false, default)).Skipped);
        Assert.Equal(2, await db.EntityRelationshipLinks.CountAsync());
        Assert.True(await db.Entities.Where(row => row.Id == movie.Id).Select(row => row.IsOrganized).SingleAsync());
    }

    [Fact]
    public async Task HiddenMissingArchivedClaimedFilelessAndMountedItemsAreUnavailableAndTagsAreCheckedAtApply() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var movie = Seed(db);
        var tag = Add(db, EntityKind.Tag);
        var hidden = Add(db, EntityKind.Movie, true);
        hidden.IsNsfw = true;
        var archived = Add(db, EntityKind.Movie, true);
        archived.IsLibraryArchived = true;
        var claimed = Add(db, EntityKind.Movie, true);
        claimed.LifecycleClaimKind = EntityLifecycleClaimKind.DeletingFiles;
        claimed.LifecycleClaimedAt = DateTimeOffset.UtcNow;
        claimed.LifecycleClaimId = Guid.NewGuid();
        var child = Add(db, EntityKind.Movie, true);
        child.ParentEntityId = claimed.Id;
        var mounted = Add(db, EntityKind.Movie, true);
        var connection = Guid.NewGuid();
        var root = Guid.NewGuid();
        db.IntegrationConnections.Add(new IntegrationConnectionRow {
            Id = connection, Name = "Fixture", PluginId = Guid.NewGuid().ToString(), BaseUrl = "https://example.test/",
            Enabled = false, Revision = 1, Status = ConnectionStatus.Disabled
        });
        db.LibraryRoots.Add(new LibraryRootRow { Id = root, Path = "/sample/mount", Label = "Mounted" });
        db.ExternalLibraryMounts.Add(new ExternalLibraryMountRow {
            Id = Guid.NewGuid(), LibraryRootId = root, ConnectionId = connection,
            RemoteRootId = Guid.NewGuid().ToString(), RemotePath = "/example", LocalPath = "/sample/mount"
        });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = mounted.Id, LibraryRootId = root });
        var missing = Add(db, EntityKind.Movie);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var store = Store(db);
        var request = new PreviewBulkEditRequest([movie.Id, hidden.Id, archived.Id, claimed.Id, child.Id, mounted.Id, missing.Id,
            Guid.NewGuid(), tag.Id], [tag.Id], [], true);
        var items = (await store.PreviewAsync(request, true, default)).Items;
        Assert.Equal(request.EntityIds, items.Select(item => item.EntityId));
        Assert.True(items[0].WillChange);
        Assert.All(items.Skip(1), item => Assert.Equal(new BulkEditPreviewItem(item.EntityId, null, false, true, null), item));
        Assert.All((await store.PreviewAsync(request with { AddTagIds = [movie.Id] }, true, default)).Items, item => Assert.True(item.Skipped));
        var apply = await Prepare(store, request with { EntityIds = [movie.Id] });
        await db.Entities.Where(row => row.Id == tag.Id).ExecuteUpdateAsync(update => update.SetProperty(row => row.IsNsfw, true));
        Assert.True((await store.ApplyAsync(apply, true, default)).Skipped);
        Assert.Empty(await db.BulkEditReceipts.ToArrayAsync());
        Assert.Empty(await db.EntityRelationshipLinks.ToArrayAsync());
    }

    [Fact]
    public async Task FailedReceiptInsertRollsBackBothFlagAndRelationshipWrites() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var movie = Seed(db);
        var tag = Add(db, EntityKind.Tag);
        await db.SaveChangesAsync();
        // The account has disappeared. The receipt's owner FK will fail after the item is written.
        var store = Store(db, Guid.NewGuid());
        var request = await Prepare(store, new PreviewBulkEditRequest([movie.Id], [tag.Id], [], true));
        await Assert.ThrowsAsync<DbUpdateException>(() => store.ApplyAsync(request, false, default));

        await using var verify = database.CreateContext();
        Assert.False(await verify.Entities.Where(row => row.Id == movie.Id).Select(row => row.IsOrganized).SingleAsync());
        Assert.Empty(await verify.EntityRelationshipLinks.ToArrayAsync());
        Assert.Equal(0, await References(verify, tag.Id));
        Assert.Empty(await verify.BulkEditReceipts.ToArrayAsync());
    }

    [Fact]
    public async Task ReplayingAnAlreadySatisfiedEditNeverChangesTheItemOrMakesAnExistingFlagUndoable() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var movie = Seed(db);
        movie.IsOrganized = true;
        var tag = Add(db, EntityKind.Tag);
        db.EntityRelationshipLinks.Add(Link(movie, tag, 7));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var before = await Links(db);
        var store = Store(db);
        var preview = new PreviewBulkEditRequest([movie.Id], [tag.Id], [], true);
        var item = Assert.Single((await store.PreviewAsync(preview, false, default)).Items);
        Assert.False(item.Skipped);
        Assert.False(item.WillChange);
        Assert.NotNull(item.Revision);
        var request = new ApplyBulkEditRequest(Guid.NewGuid(), movie.Id, item.Revision, [tag.Id], [], true);
        var unchanged = new BulkEditResult(false, false);
        Assert.Equal(unchanged, await store.ApplyAsync(request, false, default));
        Assert.Equal(unchanged, await store.ApplyAsync(request, false, default));
        Assert.Equal(unchanged, await store.UndoAsync(new UndoBulkEditRequest(request.OperationId, movie.Id), false, default));
        Assert.Equal(item, Assert.Single((await store.PreviewAsync(preview, false, default)).Items));
        Assert.Equal(before, await Links(db));
        Assert.True(await db.Entities.Where(row => row.Id == movie.Id).Select(row => row.IsOrganized).SingleAsync());
    }

    private static async Task<ApplyBulkEditRequest> Prepare(EfBulkEditStore store, PreviewBulkEditRequest request) {
        var item = Assert.Single((await store.PreviewAsync(request, false, default)).Items);
        Assert.True(item.WillChange);
        Assert.NotNull(item.Revision);
        return new(Guid.NewGuid(), item.EntityId, item.Revision, request.AddTagIds, request.RemoveTagIds, request.MarkOrganized);
    }

    private static Task<int> References(PrismediaDbContext db, Guid tag) =>
        db.EntityReferenceCounts.Where(row => row.EntityId == tag).SumAsync(row => row.CountTotal);

    private static Task<string[]> Links(PrismediaDbContext db) => db.EntityRelationshipLinks.AsNoTracking()
        .OrderBy(row => row.TargetEntityId).Select(row => System.Text.Json.JsonSerializer.Serialize(row,
            (System.Text.Json.JsonSerializerOptions?)null)).ToArrayAsync();

    private static EfBulkEditStore Store(PrismediaDbContext db, Guid? userId = null) {
        var user = TestUserContext.Admin(userId ?? TestUserContext.UserId);
        return new(db, user, new EfEntityLibraryVisibilityFilter(db, user),
            new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)), TimeProvider.System);
    }

    private static EntityRow Seed(PrismediaDbContext db) {
        db.Users.Add(new UserRow { Id = TestUserContext.UserId, Username = "curator", NormalizedUsername = "curator",
            DisplayName = "Curator", Role = UserRole.Admin });
        return Add(db, EntityKind.Movie, true);
    }

    private static EntityRow Add(PrismediaDbContext db, EntityKind kind, bool source = false) {
        var now = DateTimeOffset.UtcNow;
        var row = new EntityRow { Id = Guid.NewGuid(), Title = "Sample", KindCode = kind.ToCode(), UpdatedAt = now, CreatedAt = now };
        db.Entities.Add(row);
        if (source) db.EntityFiles.Add(new EntityFileRow {
            Id = Guid.NewGuid(), EntityId = row.Id, Role = EntityFileRole.Source,
            Path = $"/sample/{row.Id}.mp4", CreatedAt = now, UpdatedAt = now
        });
        return row;
    }

    private static EntityRelationshipLinkRow Link(EntityRow item, EntityRow target, int order) => new() {
        EntityId = item.Id, TargetEntityId = target.Id, TargetKindCode = target.KindCode, Label = "Original",
        RelationshipCode = (target.KindCode == EntityKind.Tag.ToCode() ? RelationshipKind.Tags : RelationshipKind.Studio).ToCode(),
        SortOrder = order, MetadataJson = "{\"note\": \"preserve\"}", CreatedAt = DateTimeOffset.UtcNow
    };
}
