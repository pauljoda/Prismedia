using Microsoft.EntityFrameworkCore;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Videos;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Covers which episode is prepared ahead of time while another one plays.</summary>
public sealed class RemuxTimelineReadAheadTests {
    [Fact]
    public async Task PreparesTheNextAvailableEpisodeAcrossSeasons() {
        await using var db = new PrismediaDbContext(new DbContextOptionsBuilder<PrismediaDbContext>()
            .UseInMemoryDatabase($"remux-read-ahead-{Guid.NewGuid():N}")
            .Options);
        var series = Add(db, EntityKind.VideoSeries, null, null);
        // Rows are added out of order so the result depends on series order, not insertion order.
        var secondSeason = Add(db, EntityKind.VideoSeason, series, 2);
        var firstSeason = Add(db, EntityKind.VideoSeason, series, 1);
        var last = Add(db, EntityKind.VideoEpisode, secondSeason, 2);
        var premiere = Add(db, EntityKind.VideoEpisode, secondSeason, 1);
        var finale = Add(db, EntityKind.VideoEpisode, firstSeason, 3);
        Add(db, EntityKind.VideoEpisode, firstSeason, 2, isWanted: true);
        var first = Add(db, EntityKind.VideoEpisode, firstSeason, 1);
        var movie = Add(db, EntityKind.Movie, null, null);
        await db.SaveChangesAsync();

        Assert.Equal(finale, await Next(first));
        Assert.Equal(premiere, await Next(finale));
        Assert.Equal(last, await Next(premiere));
        Assert.Null(await Next(last));
        Assert.Null(await Next(movie));

        Task<Guid?> Next(Guid id) => RemuxTimelineReadAhead.FindNextEpisodeAsync(db, id, CancellationToken.None);
    }

    private static Guid Add(PrismediaDbContext db, EntityKind kind, Guid? parent, int? order, bool isWanted = false) {
        var row = new EntityRow {
            Id = Guid.NewGuid(),
            KindCode = kind.ToCode(),
            Title = kind.ToString(),
            ParentEntityId = parent,
            SortOrder = order,
            IsWanted = isWanted,
        };
        db.Entities.Add(row);
        return row.Id;
    }
}
