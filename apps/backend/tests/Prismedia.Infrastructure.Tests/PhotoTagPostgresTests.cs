using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Photos;
using Prismedia.Application.Security;
using Prismedia.Contracts.Photos;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Entities.Mappers;
using Prismedia.Infrastructure.Entities.Thumbnails;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Plugins;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Tags as the Photos page counts, filters, and edits them.</summary>
[Trait("Category", "PostgreSQL")]
public sealed class PhotoTagPostgresTests : IAsyncLifetime {
    private static readonly DateTimeOffset Added = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private PostgresTestDatabase _database = null!;
    private Guid _lake;
    private Guid _peak;
    private Guid _beach;
    private Guid _plain;
    private Guid _film;

    public async Task InitializeAsync() {
        _database = await PostgresTestDatabase.CreateAsync();
        await using var db = _database.CreateContext();
        _lake = Add(db, EntityKind.Image, "lake");
        _peak = Add(db, EntityKind.Image, "peak");
        _beach = Add(db, EntityKind.Image, "beach");
        _plain = Add(db, EntityKind.Image, "plain");
        _film = Add(db, EntityKind.Movie, "film");
        var water = Add(db, EntityKind.Tag, "Water");
        var mountain = Add(db, EntityKind.Tag, "mountain");
        var secret = Add(db, EntityKind.Tag, "secret", nsfw: true);
        Link(db, water, _lake, _beach, _film);
        Link(db, mountain, _lake, _peak);
        Link(db, secret, _beach);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() {
        if (_database is not null) await _database.DisposeAsync();
    }

    [Fact]
    public async Task CountsCoverOnlyMatchingPhotosAndTagsTheViewerMaySee() {
        await using var db = _database.CreateContext();

        var all = await Reads(db).GetTagsAsync(new PhotoQuery { HideNsfw = true }, CancellationToken.None);
        Assert.Equal([("mountain", 2), ("Water", 2)], all.Tags.Select(tag => (tag.Name, tag.Count)));
        Assert.Equal((1, 4), (all.UntaggedCount, all.TotalCount));

        var water = all.Tags.Single(tag => tag.Name == "Water").Id;
        var mountain = all.Tags.Single(tag => tag.Name == "mountain").Id;
        var both = new PhotoQuery { TagIds = [water, mountain] };
        Assert.Equal("lake", Assert.Single((await Reads(db).ListPhotosAsync(both, 0, 10, CancellationToken.None)).Items).Title);
        var untagged = new PhotoQuery { Untagged = true };
        Assert.Equal("plain", Assert.Single((await Reads(db).ListPhotosAsync(untagged, 0, 10, CancellationToken.None)).Items).Title);
        var picked = await Reads(db).GetTagsAsync(new PhotoQuery { PhotoIds = [_lake, _plain, _film] }, CancellationToken.None);
        Assert.Equal([("mountain", 1), ("Water", 1)], picked.Tags.Select(tag => (tag.Name, tag.Count)));
        Assert.Equal((1, 2), (picked.UntaggedCount, picked.TotalCount));
        var unknown = new PhotoQuery { TagIds = [Guid.Empty] };
        Assert.Equal(0, (await Reads(db).GetTimelineAsync(unknown, CancellationToken.None)).TotalCount);
    }

    [Fact]
    public async Task EditingSeveralPhotosKeepsTheirOtherTagsAndLeavesOtherMediaAlone() {
        await using (var db = _database.CreateContext()) {
            var editor = new PhotoTagEditor(Reads(db), new EntityMetadataApplyService(db, new PluginArtworkServiceOptions(Path.GetTempPath())));
            var updated = await editor.ApplyAsync(
                new PhotoTagsUpdateRequest([_lake, _beach, _plain, _film], [" Holiday ", "water", "holiday"], ["MOUNTAIN"]),
                CancellationToken.None);
            Assert.Equal(3, updated);
            Assert.Equal(0, await editor.ApplyAsync(
                new PhotoTagsUpdateRequest([_lake], ["holiday"], ["mountain"]),
                CancellationToken.None));
        }

        await using var after = _database.CreateContext();
        Assert.Equal(["Holiday", "Water"], await TagsOf(after, _lake));
        Assert.Equal(["Holiday", "Water", "secret"], await TagsOf(after, _beach));
        Assert.Equal(["Holiday", "Water"], await TagsOf(after, _plain));
        Assert.Equal(["mountain"], await TagsOf(after, _peak));
        Assert.Equal(["Water"], await TagsOf(after, _film));
        Assert.Equal(4, await after.Entities.CountAsync(entity => entity.KindCode == EntityKind.Tag.ToCode()));
    }

    private static async Task<string[]> TagsOf(PrismediaDbContext db, Guid id) =>
        (await db.EntityRelationshipLinks
            .Where(link => link.EntityId == id)
            .Join(db.Entities, link => link.TargetEntityId, tag => tag.Id, (_, tag) => tag.Title)
            .ToArrayAsync())
        .Order(StringComparer.Ordinal)
        .ToArray();

    private static Guid Add(PrismediaDbContext db, EntityKind kind, string title, bool nsfw = false) {
        var id = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = id,
            KindCode = kind.ToCode(),
            Title = title,
            IsNsfw = nsfw,
            CreatedAt = Added,
            UpdatedAt = Added
        });
        return id;
    }

    private static void Link(PrismediaDbContext db, Guid tag, params Guid[] owners) {
        foreach (var owner in owners) {
            db.EntityRelationshipLinks.Add(new EntityRelationshipLinkRow {
                EntityId = owner,
                RelationshipCode = RelationshipKind.Tags.ToCode(),
                Label = "Tags",
                TargetEntityId = tag,
                TargetKindCode = EntityKind.Tag.ToCode(),
                CreatedAt = Added
            });
        }
    }

    private static EfEntityReadService Reads(PrismediaDbContext db) {
        ICurrentUserContext user = TestUserContext.Admin();
        var repository = new EfEntityRepository(db, user, EntityMappers.Kinds(db), EntityMappers.Capabilities(db, user));
        return new EfEntityReadService(db, user, repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));
    }
}
