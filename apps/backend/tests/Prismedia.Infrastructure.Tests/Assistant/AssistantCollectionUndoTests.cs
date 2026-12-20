using Microsoft.EntityFrameworkCore;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Collections;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests.Assistant;

public sealed class AssistantCollectionUndoTests {
    [Fact]
    public async Task UndoOnlyDeletesTheOriginalUnchangedCollectionAndNeverItsMedia() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var owner = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Users.Add(new UserRow { Id = owner, Username = "owner", NormalizedUsername = "OWNER", DisplayName = "Owner", CreatedAt = now, UpdatedAt = now });
        Guid AddEntity(EntityKind kind, string title) {
            var id = Guid.NewGuid();
            db.Entities.Add(new EntityRow { Id = id, KindCode = kind.ToCode(), Title = title, CreatedAt = now, UpdatedAt = now });
            if (kind == EntityKind.Collection) db.CollectionDetails.Add(new CollectionDetailRow { EntityId = id, OwnerUserId = owner });
            return id;
        }
        var movie = AddEntity(EntityKind.Movie, "A");
        var extra = AddEntity(EntityKind.Movie, "B");
        var untouched = AddEntity(EntityKind.Collection, "Untouched");
        var expanded = AddEntity(EntityKind.Collection, "Expanded");
        var renamed = AddEntity(EntityKind.Collection, "Renamed");
        await db.SaveChangesAsync();
        var store = new CollectionCommandPersistence(db, new EfEntityCatalogQuery(db, new EfEntityLibraryVisibilityFilter(db, TestUserContext.Admin())));
        var original = await store.AddManualItemsAsync(untouched, owner, [movie], default);
        Assert.NotNull(original);
        Assert.Single(original.ItemIds);
        Assert.False(await store.DeleteUnchangedAsync(untouched, Guid.NewGuid(), original, default));
        Assert.True(await store.DeleteUnchangedAsync(untouched, owner, original, default));
        Assert.True(await db.Entities.AnyAsync(entity => entity.Id == movie));
        Assert.False(await db.CollectionItemDetails.AnyAsync(item => item.CollectionEntityId == untouched));

        var first = await store.AddManualItemsAsync(expanded, owner, [movie], default);
        var second = await store.AddManualItemsAsync(expanded, owner, [movie, extra], default);
        Assert.Single(second!.ItemIds);
        Assert.False(await store.DeleteUnchangedAsync(expanded, owner, first!, default));
        Assert.False(await store.DeleteUnchangedAsync(expanded, owner, second, default));
        Assert.Equal(2, await db.CollectionItemDetails.CountAsync(item => item.CollectionEntityId == expanded));

        Assert.Equal(1, await store.RemoveItemsAsync(expanded, owner, first!.ItemIds, [], default));
        var replacement = await store.AddManualItemsAsync(expanded, owner, [movie], default);
        Assert.Equal(0, await store.RemoveItemsAsync(expanded, owner, first.ItemIds, [], default));
        var replacementId = Assert.Single(replacement!.ItemIds);
        Assert.True(await db.CollectionItemDetails.AnyAsync(item => item.Id == replacementId));

        var last = await store.AddManualItemsAsync(renamed, owner, [movie], default);
        await db.Entities.Where(entity => entity.Id == renamed).ExecuteUpdateAsync(update => update
            .SetProperty(entity => entity.Title, "Edited").SetProperty(entity => entity.UpdatedAt, now.AddMinutes(1)));
        Assert.False(await store.DeleteUnchangedAsync(renamed, owner, last!, default));
    }
}
