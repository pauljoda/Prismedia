using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Media.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// .NET stores an emoji as two characters and PostgreSQL counts it as one, so a stored path must still be
/// recognized when it holds one. Only a real PostgreSQL shows the difference.
/// </summary>
[Trait("Category", "PostgreSQL")]
public sealed class WideCharacterPathPostgresTests : IAsyncLifetime {
    private readonly Guid _rootId = Guid.NewGuid();
    private PostgresTestDatabase _database = null!;

    public async Task InitializeAsync() {
        _database = await PostgresTestDatabase.CreateAsync();
        await using var db = _database.CreateContext();
        db.LibraryRoots.Add(new LibraryRootRow {
            Id = _rootId, Path = "/media/videos", Label = "Videos", Enabled = true, Recursive = true,
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() {
        if (_database is not null) await _database.DisposeAsync();
    }

    [Theory]
    [InlineData("/media/videos/test🎬clip.mp4")]
    [InlineData("/media/videos/🎉 Party 👨‍👩‍👧/clip.mp4")]
    [InlineData("/media/videos/𠮷野家.mp4")]
    [InlineData("/media/videos/plain é ñ.mp4")]
    public async Task ARescanKeepsTheVideoItAlreadyKnows(string path) {
        var first = await ScanAsync(Standalone(path));

        var second = await ScanAsync(Standalone(path));

        Assert.Equal(first, second);
        await using var db = _database.CreateContext();
        Assert.Single(await db.Entities.AsNoTracking().ToArrayAsync());
    }

    [Fact]
    public async Task ARescanKeepsTheMovieOfAFolderItAlreadyKnows() {
        const string folder = "/media/videos/Movie 🎬 Night (2020)";
        VideoUpsertItem Movie(string file) => new($"{folder}/{file}", "Movie Night", _rootId, false,
            PlayableVideoScanPlacement.Movie, Movie: new MovieScanInfo(folder, "Movie Night"));
        await ScanAsync(Movie("movie.mkv"));

        await ScanAsync(Movie("movie remastered.mkv"));

        await using var db = _database.CreateContext();
        Assert.Single(await db.Entities.AsNoTracking()
            .Where(entity => entity.KindCode == EntityKind.Movie.ToCode()).ToArrayAsync());
    }

    [Fact]
    public async Task AMovedFileKeepsItsVideo() {
        const string before = "/media/videos/old 🎬.mp4";
        const string after = "/media/videos/new 🎬🎬.mp4";
        var video = Assert.Single(await ScanAsync(Standalone(before)));

        await using (var db = _database.CreateContext()) {
            Assert.Equal([video], await new LibraryScanPersistenceService(db)
                .RebindPlayableVideoSourceAsync(before, after, default));
        }

        Assert.Equal([video], await ScanAsync(Standalone(after)));
    }

    private VideoUpsertItem Standalone(string path) =>
        new(path, "clip", _rootId, false, PlayableVideoScanPlacement.Standalone);

    private async Task<IReadOnlyList<Guid>> ScanAsync(params VideoUpsertItem[] items) {
        await using var db = _database.CreateContext();
        return await new LibraryScanPersistenceService(db).UpsertVideosBatchAsync(items, default);
    }
}
