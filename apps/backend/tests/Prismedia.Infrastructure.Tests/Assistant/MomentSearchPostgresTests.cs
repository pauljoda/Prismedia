using Prismedia.Application.Assistant.Moments;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Assistant;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests.Assistant;

/// <summary>
/// Runs moment search against real PostgreSQL full-text search: stemmed dialogue matches with
/// timestamps, and a member never finds dialogue from a library they cannot open.
/// </summary>
public sealed class MomentSearchPostgresTests {
    [Fact]
    public async Task FindsStemmedDialogueOnlyInLibrariesTheCallerCanOpen() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var now = DateTimeOffset.UtcNow;
        var grantedRoot = Guid.NewGuid();
        var restrictedRoot = Guid.NewGuid();
        var grantedEpisode = Guid.NewGuid();
        var restrictedEpisode = Guid.NewGuid();
        await using (var db = database.CreateContext()) {
            db.LibraryRoots.AddRange(
                new LibraryRootRow { Id = grantedRoot, Path = "/media/granted", Label = "Granted" },
                new LibraryRootRow { Id = restrictedRoot, Path = "/media/restricted", Label = "Restricted" });
            db.Entities.AddRange(
                Episode(grantedEpisode, "Sparky Under the Weather", now),
                Episode(restrictedEpisode, "Private Fever Dream", now));
            db.EntityLibraryRoots.AddRange(
                new EntityLibraryRootRow { EntityId = grantedEpisode, LibraryRootId = grantedRoot },
                new EntityLibraryRootRow { EntityId = restrictedEpisode, LibraryRootId = restrictedRoot });
            AddCue(db, grantedEpisode, 64, "He has a high fever. We need Nurse Joy right away!", now);
            AddCue(db, restrictedEpisode, 30, "Another fever in a library you cannot see.", now);
            await db.SaveChangesAsync();
        }

        await using var memberDb = database.CreateContext();
        var reader = Reader(memberDb, TestUserContext.Member(grantedRoot));
        var hits = await reader.SearchAsync(new MomentSearchQuery(["fevers"], null, HideNsfw: true), CancellationToken.None);

        var cue = Assert.Single(hits.Cues);
        Assert.Equal(grantedEpisode, cue.EntityId);
        Assert.Equal(64, cue.StartSeconds);
        Assert.DoesNotContain(restrictedEpisode, hits.Entities.Keys);
        Assert.DoesNotContain(hits.Texts, text => text.EntityId == restrictedEpisode);

        await using var adminDb = database.CreateContext();
        var everything = await Reader(adminDb, TestUserContext.Admin())
            .SearchAsync(new MomentSearchQuery(["fever"], null, HideNsfw: true), CancellationToken.None);
        Assert.Equal(2, everything.Cues.Select(item => item.EntityId).Distinct().Count());
    }

    private static EfMomentSearchReader Reader(Persistence.PrismediaDbContext db, Application.Security.ICurrentUserContext user) {
        var visibility = new EfEntityLibraryVisibilityFilter(db, user);
        return new EfMomentSearchReader(db, new EfAssistantCatalogReader(db, visibility, user));
    }

    private static EntityRow Episode(Guid id, string title, DateTimeOffset now) => new() {
        Id = id, KindCode = EntityKind.VideoEpisode.ToCode(), Title = title, CreatedAt = now, UpdatedAt = now,
    };

    private static void AddCue(Persistence.PrismediaDbContext db, Guid entityId, double start, string text, DateTimeOffset now) {
        var subtitleId = Guid.NewGuid();
        db.EntitySubtitles.Add(new EntitySubtitleRow {
            Id = subtitleId, EntityId = entityId, Language = "en", Format = "vtt", SourceKey = subtitleId.ToString(),
            StoragePath = $"/data/subtitles/{subtitleId}.vtt", SourceFormat = "srt", CreatedAt = now,
        });
        db.SubtitleCues.Add(new SubtitleCueRow {
            SubtitleId = subtitleId, Ordinal = 1, EntityId = entityId, StartSeconds = start, EndSeconds = start + 3, Text = text, Language = "en",
        });
    }
}
