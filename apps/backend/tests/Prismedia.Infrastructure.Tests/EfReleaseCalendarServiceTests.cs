using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Acquisition;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Acquisition;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

public sealed class EfReleaseCalendarServiceTests {
    [Fact]
    public async Task IncludesUnmonitoredRequestsOnceWithRealAvailabilityAndOverlappingPartialDates() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var start = new DateOnly(2026, 8, 18);
        var service = new EfReleaseCalendarService(db, new FixedTimeProvider(now));
        var request = new AcquisitionRow {
            Id = Guid.NewGuid(), EntityId = Guid.NewGuid(), Title = "North Star", Kind = EntityKind.Movie,
            Status = AcquisitionStatus.Pending, UpdatedAt = now
        };
        var id = request.EntityId.Value;
        var entity = new EntityRow { Id = id, Title = request.Title, KindCode = request.Kind.ToCode() };
        var release = Date(id, EntityDateType.Release, "2026-08", new DateOnly(2026, 8, 1), now);
        release.Precision = DatePrecision.Month.ToCode();
        db.AddRange(entity, request, release);
        await db.SaveChangesAsync();

        Assert.Empty(await service.ListAsync(start.AddMonths(-1), start, true, default));
        var entry = Assert.Single(await service.ListAsync(start, start, true, default, includeRequests: true));
        Assert.Null(entry.MonitorId);
        Assert.Equal(request.Id, entry.AcquisitionId);
        Assert.False(entry.HasSourceMedia);
        Assert.Equal(DatePrecision.Month, entry.Precision);
        Assert.Empty(await service.ListAsync(start.AddMonths(1), start.AddMonths(1), true, default, true));

        request.Status = AcquisitionStatus.Cancelled;
        await db.SaveChangesAsync();
        Assert.Empty(await service.ListAsync(start, start, true, default, true));
        request.Status = AcquisitionStatus.Imported;
        var monitor = new MonitorRow {
            Id = Guid.NewGuid(), EntityId = id, AcquisitionId = request.Id, Title = request.Title,
            Kind = request.Kind, Status = MonitorStatus.Active
        };
        var poster = new EntityFileRow { Id = Guid.NewGuid(), EntityId = id, Role = EntityFileRole.Poster, Path = "/assets/star.jpg" };
        db.AddRange(monitor, poster, new EntityFileRow { Id = Guid.NewGuid(), EntityId = id, Role = EntityFileRole.Source, Path = "/assets/star.mp4" });
        await db.SaveChangesAsync();
        entry = Assert.Single(await service.ListAsync(start, start, true, default, true));
        Assert.Equal(monitor.Id, entry.MonitorId);
        Assert.Equal(poster.Path, entry.PosterUrl);
        Assert.True(entry.HasSourceMedia);

        entity.IsNsfw = true;
        await db.SaveChangesAsync();
        Assert.Empty(await service.ListAsync(start, start, true, default, true));
        Assert.Single(await service.ListAsync(start, start, false, default, true));
        entity.IsLibraryArchived = true;
        await db.SaveChangesAsync();
        Assert.Empty(await service.ListAsync(start, start, false, default, true));
    }

    [Fact]
    public async Task ListsReleaseMilestonesAndMarksTheProfileGate() {
        await using var db = CreateContext();
        var now = new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.Zero);
        var entityId = Guid.NewGuid();
        var profileId = Guid.NewGuid();
        var acquisitionId = Guid.NewGuid();
        var monitorId = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = entityId,
            KindCode = EntityKind.Movie.ToCode(),
            Title = "Toy Story 5",
            IsWanted = true,
            CreatedAt = now,
            UpdatedAt = now
        });
        db.BookAcquisitionProfiles.Add(new BookAcquisitionProfileRow {
            Id = profileId,
            Kind = EntityKind.Movie,
            DisplayName = "Wait for digital",
            TargetLibraryRootId = Guid.NewGuid(),
            PathTemplate = MediaNamingTemplates.MovieDefault,
            SearchAfterDateType = EntityDateType.DigitalRelease,
            SearchDelayDays = 2,
            CreatedAt = now,
            UpdatedAt = now
        });
        db.Acquisitions.Add(new AcquisitionRow {
            Id = acquisitionId,
            EntityId = entityId,
            ProfileId = profileId,
            Kind = EntityKind.Movie,
            Status = AcquisitionStatus.WaitingForRelease,
            Title = "Toy Story 5",
            PosterUrl = "https://images.test/toy-story-5.jpg",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.Monitors.Add(new MonitorRow {
            Id = monitorId,
            EntityId = entityId,
            AcquisitionId = acquisitionId,
            Kind = EntityKind.Movie,
            Status = MonitorStatus.Active,
            Title = "Toy Story 5",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EntityDates.AddRange(
            Date(entityId, EntityDateType.TheatricalRelease, "2026-06-19", new DateOnly(2026, 6, 19), now),
            Date(entityId, EntityDateType.DigitalRelease, "2026-08-14", new DateOnly(2026, 8, 14), now),
            Date(entityId, EntityDateType.Birth, "1995-01-01", new DateOnly(1995, 1, 1), now));
        await db.SaveChangesAsync();

        var service = new EfReleaseCalendarService(db, new FixedTimeProvider(now));
        var events = await service.ListAsync(
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 12, 31),
            hideNsfw: false,
            CancellationToken.None);

        Assert.Equal(2, events.Count);
        Assert.Contains(events, item => item.DateType == EntityDateType.TheatricalRelease && !item.IsSearchGate);
        var gate = Assert.Single(events, item => item.IsSearchGate);
        Assert.Equal(EntityDateType.DigitalRelease, gate.DateType);
        Assert.Equal(new DateOnly(2026, 8, 16), gate.SearchNotBefore);
        Assert.False(gate.IsSearchEligible);
        Assert.Equal(AcquisitionStatus.WaitingForRelease, gate.AcquisitionStatus);
    }

    [Fact]
    public async Task IncludesStructuralParentContextForNestedCalendarEntries() {
        await using var db = CreateContext();
        var now = new DateTimeOffset(2026, 7, 27, 12, 0, 0, TimeSpan.Zero);
        var seriesId = Guid.NewGuid();
        var seasonId = Guid.NewGuid();
        var monitorId = Guid.NewGuid();
        db.Entities.AddRange(
            new EntityRow {
                Id = seriesId,
                KindCode = EntityKind.VideoSeries.ToCode(),
                Title = "It's Always Sunny in Philadelphia",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = seasonId,
                KindCode = EntityKind.VideoSeason.ToCode(),
                Title = "Season 15",
                ParentEntityId = seriesId,
                IsWanted = true,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.Monitors.Add(new MonitorRow {
            Id = monitorId,
            EntityId = seasonId,
            Kind = EntityKind.VideoSeason,
            Status = MonitorStatus.Active,
            Title = "Season 15",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EntityDates.Add(Date(
            seasonId,
            EntityDateType.Air,
            "2026-07-20",
            new DateOnly(2026, 7, 20),
            now));
        await db.SaveChangesAsync();

        var service = new EfReleaseCalendarService(db, new FixedTimeProvider(now));
        var calendarEvent = Assert.Single(await service.ListAsync(
            new DateOnly(2026, 7, 1),
            new DateOnly(2026, 7, 31),
            hideNsfw: false,
            CancellationToken.None));

        Assert.Equal(seriesId, calendarEvent.ParentEntityId);
        Assert.Equal(EntityKind.VideoSeries, calendarEvent.ParentKind);
        Assert.Equal("It's Always Sunny in Philadelphia", calendarEvent.ParentTitle);
    }

    [Fact]
    public async Task IncludesSeriesContextForEpisodeCalendarEntries() {
        await using var db = CreateContext();
        var now = new DateTimeOffset(2026, 8, 7, 12, 0, 0, TimeSpan.Zero);
        var seriesId = Guid.NewGuid();
        var seasonId = Guid.NewGuid();
        var episodeId = Guid.NewGuid();
        db.Entities.AddRange(
            new EntityRow {
                Id = seriesId,
                KindCode = EntityKind.VideoSeries.ToCode(),
                Title = "Ted Lasso",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = seasonId,
                KindCode = EntityKind.VideoSeason.ToCode(),
                Title = "Season 4",
                ParentEntityId = seriesId,
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = episodeId,
                KindCode = EntityKind.VideoEpisode.ToCode(),
                Title = "Curiouser and Curiouser",
                ParentEntityId = seasonId,
                IsWanted = true,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.Monitors.Add(new MonitorRow {
            Id = Guid.NewGuid(),
            EntityId = episodeId,
            Kind = EntityKind.VideoEpisode,
            Status = MonitorStatus.Active,
            Title = "Curiouser and Curiouser",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EntityDates.Add(Date(
            episodeId,
            EntityDateType.Air,
            "2026-08-11",
            new DateOnly(2026, 8, 11),
            now));
        await db.SaveChangesAsync();

        var service = new EfReleaseCalendarService(db, new FixedTimeProvider(now));
        var calendarEvent = Assert.Single(await service.ListAsync(
            new DateOnly(2026, 8, 1),
            new DateOnly(2026, 8, 31),
            hideNsfw: false,
            CancellationToken.None));

        Assert.Equal(seasonId, calendarEvent.ParentEntityId);
        Assert.Equal("Season 4", calendarEvent.ParentTitle);
        Assert.Equal("Ted Lasso", calendarEvent.GrandparentTitle);
    }

    [Fact]
    public async Task MarksDigitalVodAsTheGateForAStreamingPreference() {
        await using var db = CreateContext();
        var now = new DateTimeOffset(2026, 7, 24, 12, 0, 0, TimeSpan.Zero);
        var entityId = Guid.NewGuid();
        var profileId = Guid.NewGuid();
        var acquisitionId = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = entityId,
            KindCode = EntityKind.Movie.ToCode(),
            Title = "Avatar Aang: The Last Airbender",
            IsWanted = true,
            CreatedAt = now,
            UpdatedAt = now
        });
        db.BookAcquisitionProfiles.Add(new BookAcquisitionProfileRow {
            Id = profileId,
            Kind = EntityKind.Movie,
            DisplayName = "Wait for streaming",
            TargetLibraryRootId = Guid.NewGuid(),
            PathTemplate = MediaNamingTemplates.MovieDefault,
            SearchAfterDateType = EntityDateType.StreamingRelease,
            CreatedAt = now,
            UpdatedAt = now
        });
        db.Acquisitions.Add(new AcquisitionRow {
            Id = acquisitionId,
            EntityId = entityId,
            ProfileId = profileId,
            Kind = EntityKind.Movie,
            Status = AcquisitionStatus.WaitingForRelease,
            Title = "Avatar Aang: The Last Airbender",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.Monitors.Add(new MonitorRow {
            Id = Guid.NewGuid(),
            EntityId = entityId,
            AcquisitionId = acquisitionId,
            Kind = EntityKind.Movie,
            Status = MonitorStatus.Active,
            Title = "Avatar Aang: The Last Airbender",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EntityDates.Add(Date(
            entityId,
            EntityDateType.DigitalRelease,
            "2026-07-25",
            new DateOnly(2026, 7, 25),
            now));
        await db.SaveChangesAsync();

        var calendarEvent = Assert.Single(await new EfReleaseCalendarService(db, new FixedTimeProvider(now)).ListAsync(
            new DateOnly(2026, 7, 1),
            new DateOnly(2026, 7, 31),
            hideNsfw: false,
            CancellationToken.None));

        Assert.Equal(EntityDateType.DigitalRelease, calendarEvent.DateType);
        Assert.True(calendarEvent.IsSearchGate);
        Assert.Equal(new DateOnly(2026, 7, 25), calendarEvent.SearchNotBefore);
    }

    private static EntityDateRow Date(
        Guid entityId,
        EntityDateType type,
        string value,
        DateOnly sortable,
        DateTimeOffset now) => new() {
            EntityId = entityId,
            Code = type.ToCode(),
            Value = value,
            SortableValue = sortable,
            Precision = DatePrecision.Day.ToCode(),
            UpdatedAt = now
        };

    private static PrismediaDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PrismediaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
