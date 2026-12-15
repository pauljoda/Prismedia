using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Exercises the migration, persisted search choices, owner isolation and account removal.</summary>
[Trait("Category", "PostgreSQL")]
public sealed class SearchPinPostgresTests {
    [Fact]
    public async Task PinsSurviveNewSessionsAndFollowTheirOwnerThroughAccountDeletion() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var tag = Guid.NewGuid();
        var library = Guid.NewGuid();
        var movie = EntityKind.Movie.ToCode();
        var status = EntityListStatus.Unwatched.ToCode();
        var criteria = new SearchPinCriteria("  A < B ://  ", [movie, movie], 4, true, false, false, status, library, 7200, [tag, tag]);
        var blank = new SearchPinCriteria("", [], Organized: false);
        Guid first;
        await using (var db = database.CreateContext()) {
            foreach (var id in new[] { owner, other }) {
                db.Users.Add(new UserRow { Id = id, Username = id.ToString(), NormalizedUsername = id.ToString(), DisplayName = "Viewer" });
            }
            await db.SaveChangesAsync();
            var service = new SearchPinService(new EfSearchPinStore(db, TestUserContext.MemberAs(owner), TimeProvider.System));
            first = (await service.CreateAsync(new CreateSearchPinRequest("First", criteria), default)).Pin!.Id;
            await service.CreateAsync(new CreateSearchPinRequest("Second", blank), default);
            await service.RenameAsync(first, new RenameSearchPinRequest("Renamed"), default);
        }
        await using (var db = database.CreateContext()) {
            var secondUser = new EfSearchPinStore(db, TestUserContext.Admin(other), TimeProvider.System);
            Assert.Empty(await secondUser.ListAsync(default));
            Assert.Null(await secondUser.RenameAsync(first, "Changed", default));
            Assert.False(await secondUser.DeleteAsync(first, default));
            await secondUser.CreateAsync("Other", blank, default);

            var pins = await new EfSearchPinStore(db, TestUserContext.MemberAs(owner), TimeProvider.System).ListAsync(default);
            Assert.Equal(["Renamed", "Second"], pins.Select(pin => pin.Name));
            var saved = pins[0].Criteria;
            Assert.Equal(first, pins[0].Id);
            Assert.Equal("A < B ://", saved.Query);
            Assert.Equal([movie], saved.Kinds);
            Assert.Equal([tag], saved.RelationIds!);
            Assert.Equal(library, saved.LibraryRootId);
            Assert.Equal(status, saved.Status);
            Assert.True(saved.Favorite);
            Assert.False(saved.Organized);
            Assert.False(saved.HasFile);
            Assert.Equal(7200, saved.DurationMaxSeconds);
            Assert.Equal(4, saved.RatingMin);
            Assert.Empty(pins[1].Criteria.Kinds);
            Assert.False(pins[1].Criteria.Organized);

            await db.Users.Where(user => user.Id == owner).ExecuteDeleteAsync();
            Assert.Equal(other, (await db.UserSearchPins.SingleAsync()).UserId);
        }
    }
}
