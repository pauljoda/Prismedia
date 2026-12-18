using Microsoft.EntityFrameworkCore;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Consumption;
using Prismedia.Infrastructure.Entities;
using static Prismedia.Infrastructure.Tests.EntityConcurrencyTestSupport;
using Prismedia.Infrastructure.Entities.Mappers;
using Prismedia.Infrastructure.Entities.Thumbnails;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

public sealed class EfEntityShelfReadTests {
    [Fact]
    public async Task ShelfReadSkipsTotalCountAndExpensiveThumbnailContributors() {
        await using var db = new PrismediaDbContext(
            new DbContextOptionsBuilder<PrismediaDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var now = DateTimeOffset.UtcNow;
        var bookId = Guid.NewGuid();
        var olderBookId = Guid.NewGuid();
        var completedBookId = Guid.NewGuid();
        var listenedBookId = Guid.NewGuid();
        db.Entities.AddRange(new EntityRow {
            Id = bookId,
            KindCode = EntityKind.Book.ToCode(),
            Title = "Resume book",
            CreatedAt = now,
            UpdatedAt = now,
        }, new EntityRow {
            Id = olderBookId,
            KindCode = EntityKind.Book.ToCode(),
            Title = "Older resume book",
            CreatedAt = now.AddDays(-1),
            UpdatedAt = now.AddDays(-1),
        }, new EntityRow {
            Id = completedBookId,
            KindCode = EntityKind.Book.ToCode(),
            Title = "Completed book",
            CreatedAt = now.AddDays(-2),
            UpdatedAt = now,
        }, new EntityRow {
            Id = listenedBookId,
            KindCode = EntityKind.Book.ToCode(),
            Title = "Separately listened book",
            CreatedAt = now.AddDays(-3),
            UpdatedAt = now,
        });
        db.BookDetails.AddRange(
            new BookDetailRow { EntityId = bookId },
            new BookDetailRow { EntityId = olderBookId },
            new BookDetailRow { EntityId = completedBookId },
            new BookDetailRow { EntityId = listenedBookId });
        db.UserEntityStates.AddRange(new UserEntityStateRow {
            UserId = TestUserContext.UserId,
            EntityId = bookId,
            ProgressIndex = 5,
            ProgressTotal = 10,
            LastActiveAt = now,
            UpdatedAt = now,
        }, new UserEntityStateRow {
            UserId = TestUserContext.UserId,
            EntityId = olderBookId,
            ProgressIndex = 2,
            ProgressTotal = 10,
            LastActiveAt = now.AddDays(-1),
            UpdatedAt = now.AddDays(-1),
        }, new UserEntityStateRow {
            UserId = TestUserContext.UserId,
            EntityId = completedBookId,
            ProgressIndex = 10,
            ProgressTotal = 10,
            ProgressCompletedAt = now.AddMinutes(1),
            LastActiveAt = now.AddMinutes(1),
            UpdatedAt = now.AddMinutes(1),
        }, new UserEntityStateRow {
            // A Separate Book listened to without moving its reading cursor keeps only a checkpoint.
            UserId = TestUserContext.UserId,
            EntityId = listenedBookId,
            LastActiveAt = now.AddHours(-1),
            UpdatedAt = now.AddHours(-1),
        });
        db.UserProgressCheckpoints.Add(new UserProgressCheckpointRow {
            UserId = TestUserContext.UserId,
            EntityId = listenedBookId,
            Modality = ConsumptionModality.Listening,
            PositionEntityId = listenedBookId,
            Unit = ProgressUnit.Second,
            Index = 600,
            Total = 3600,
            OffsetSeconds = 600,
            UpdatedAt = now.AddHours(-1),
        });
        await db.SaveChangesAsync();

        var contributor = new CountingContributor();
        var user = TestUserContext.Admin();
        var repository = new EfEntityRepository(
            db,
            user,
            EntityMappers.Kinds(db),
            EntityMappers.Capabilities(db, user));
        var service = new EfEntityReadService(
            db,
            user,
            repository,
            [contributor],
            new EfEntityProgressTopologyResolver(db));

        var shelf = await service.ListShelfAsync(
            new EntityListQuery {
                Status = "in-progress",
                Sort = EntityListSort.LastActive,
                SortDirection = EntitySortDirection.Descending,
                Limit = 20,
            },
            CancellationToken.None);

        Assert.Equal([bookId, listenedBookId, olderBookId], shelf.Items.Select(item => item.Id));
        Assert.Null(shelf.NextCursor);
        Assert.Equal(0, contributor.InvocationCount);

        // A separate listening checkpoint can advance without touching the reading cursor.
        var state = await db.UserEntityStates.SingleAsync(row => row.EntityId == listenedBookId);
        state.ContinueDismissedAt = now;
        await db.SaveChangesAsync();
        var hidden = new EntityListQuery {
            Status = EntityListStatus.InProgress.ToCode(), Sort = EntityListSort.LastActive, Dismissed = true
        };
        Assert.Equal(listenedBookId, Assert.Single((await service.ListShelfAsync(hidden, default)).Items).Id);
        var checkpoint = await db.UserProgressCheckpoints.SingleAsync();
        checkpoint.UpdatedAt = now.AddMinutes(1);
        await db.SaveChangesAsync();
        Assert.Empty((await service.ListShelfAsync(hidden, default)).Items);
    }

    [Fact]
    [Trait("Category", "PostgreSQL")]
    public async Task ContinueDismissalPreservesProgressUntilRestoredOrResumed() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var userId = Guid.NewGuid();
        var entityId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        await SeedAsync(database, userId, entityId, EntityKind.Video, includeState: true);
        await SetPlaybackStateAsync(database, userId, entityId, 300, now.AddMinutes(-1), null);
        await using var db = database.CreateContext();
        var user = TestUserContext.Admin(userId);
        var activity = new EfConsumptionStatisticsService(db, user);
        var other = new EfConsumptionStatisticsService(db, TestUserContext.Admin(Guid.NewGuid()));
        var service = new EfEntityReadService(db, user, CreateRepository(db, userId), [], new EfEntityProgressTopologyResolver(db));
        var query = new EntityListQuery {
            Status = EntityListStatus.InProgress.ToCode(),
            Sort = EntityListSort.LastActive,
            SortDirection = EntitySortDirection.Descending
        };
        var dismissed = query with { Dismissed = true };
        Assert.False(await other.SetContinueDismissedAsync(entityId, now, true, default));
        Assert.Equal(entityId, Assert.Single((await service.ListShelfAsync(query, default)).Items).Id);
        Assert.True(await activity.SetContinueDismissedAsync(entityId, now, true, default));
        await TouchStateAsync(database, userId, entityId, default);
        Assert.Empty((await service.ListShelfAsync(query, default)).Items);
        Assert.Equal(entityId, Assert.Single((await service.ListShelfAsync(dismissed, default)).Items).Id);
        Assert.True(await activity.SetContinueDismissedAsync(entityId, null, true, default));
        Assert.Equal(300, (await db.UserEntityStates.AsNoTracking().SingleAsync()).ResumeSeconds);
        Assert.Equal(entityId, Assert.Single((await service.ListShelfAsync(query, default)).Items).Id);
        Assert.True(await activity.SetContinueDismissedAsync(entityId, now, true, default));
        await SetPlaybackStateAsync(database, userId, entityId, 310, now.AddSeconds(1), null);
        Assert.Empty((await service.ListShelfAsync(dismissed, default)).Items);
        Assert.Equal(entityId, Assert.Single((await service.ListShelfAsync(query, default)).Items).Id);
    }

    private sealed class CountingContributor : IThumbnailContributor {
        public int InvocationCount { get; private set; }

        public Task ContributeAsync(
            ThumbnailContributions contributions,
            CancellationToken cancellationToken) {
            InvocationCount++;
            return Task.CompletedTask;
        }
    }
}
