using Prismedia.Application.Consumption;
using Prismedia.Application.Consumption.Reviews;
using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Tests.Consumption;

/// <summary>What a review tells, and what it leaves out, for full, sparse and awkward periods.</summary>
public sealed class ActivityReviewServiceTests {
    private static TCard Card<TCard>(ActivityReviewResponse review) where TCard : ActivityReviewCard => Assert.Single(review.Cards.OfType<TCard>());

    private static void AssertNone<TCard>(ActivityReviewResponse review) where TCard : ActivityReviewCard => Assert.Empty(review.Cards.OfType<TCard>());

    private static string NameOf(ActivityReviewResponse review, Guid id) => Assert.Single(review.Titles, title => title.Id == id).Title;

    /// <summary>Two years with a series, five movies, a book and an album in them.</summary>
    private static ReviewHistory FullLife() {
        var history = new ReviewHistory("2026-12-20T12:00:00Z");
        var old = history.Add(EntityKind.Movie, "Old Favorite");
        for (var month = 1; month <= 12; month++) history.Play(old, $"2025-{month:00}-05T20:00:00Z", 60);

        var series = history.Add(EntityKind.VideoSeries, "Harbor Lights");
        var season = history.Add(EntityKind.VideoSeason, "Season 1", series);
        for (var episode = 0; episode < 12; episode++) {
            var id = history.Add(EntityKind.VideoEpisode, $"Episode {episode + 1}", season);
            // Six on one Saturday, then one a day.
            history.Play(id, episode < 6 ? $"2026-03-07T{10 + episode}:00:00Z" : $"2026-03-{episode + 2:00}T20:00:00Z", 45, finish: true);
        }

        var people = Enumerable.Range(1, 3).Select(index => history.Add(EntityKind.Person, $"Person {index}")).ToArray();
        var tags = Enumerable.Range(1, 3).Select(index => history.Add(EntityKind.Tag, $"Tag {index}")).ToArray();
        for (var index = 0; index < 5; index++) {
            var movie = history.Add(EntityKind.Movie, $"Movie {index + 1}");
            history.Play(movie, $"2026-{index + 4:00}-10T19:00:00Z", 100 + index, finish: true);
            foreach (var person in people) history.Cast(movie, person);
            foreach (var tag in tags) history.Tag(movie, tag);
        }

        var author = history.Add(EntityKind.BookAuthor, "An Author");
        var book = history.Add(EntityKind.Book, "A Book", author);
        history.Play(book, "2026-09-01T07:00:00Z", 200, ConsumptionActivityKind.Reading, finish: true);
        history.Play(book, "2026-10-01T07:00:00Z", 200, ConsumptionActivityKind.Reading, finish: true);

        var artist = history.Add(EntityKind.MusicArtist, "An Artist");
        var album = history.Add(EntityKind.AudioLibrary, "An Album", artist);
        for (var index = 0; index < 3; index++) {
            var song = history.Add(EntityKind.AudioTrack, $"Song {index + 1}", album);
            for (var play = 0; play < 8 - index; play++) history.Play(song, $"2026-11-02T{8 + play:00}:{index * 10:00}:00Z", 4, ConsumptionActivityKind.Listening);
        }
        return history;
    }

    [Fact]
    public async Task AFullYearTellsTheWholeStoryInOrder() {
        var review = await FullLife().Year(2026);

        Assert.Equal(2026, review.Year);
        Assert.Equal(new DateOnly(2026, 12, 20), review.LastDay);
        Assert.Equal(ActivityReviewMeasure.Time, review.Measure);
        Assert.IsType<ActivityReviewOpeningCard>(review.Cards[0]);
        Assert.IsType<ActivityReviewSummaryCard>(review.Cards[^1]);
        Assert.Equal("Episode 1", Card<ActivityReviewFirstCard>(review).Part);
        Assert.Equal("Harbor Lights", NameOf(review, Card<ActivityReviewFavoriteCard>(review).Entry.TitleId));
        Assert.Equal(ActivityReviewSpan.Month, Card<ActivityReviewTimelineCard>(review).Span);
        Assert.Equal(12, Card<ActivityReviewTimelineCard>(review).Steps.Count);
        Assert.Equal(6, Card<ActivityReviewMarathonCard>(review).PartCount);
        Assert.Equal(new DateOnly(2026, 3, 7), Card<ActivityReviewBusiestDayCard>(review).Day);
        Assert.Equal(3, Card<ActivityReviewPeopleCard>(review).People.Count);
        Assert.Equal(5, Card<ActivityReviewTagsCard>(review).Tags[0].TitleCount);
        Assert.Equal(18, Card<ActivityReviewFinishedCard>(review).Count);
        Assert.Equal(2, Assert.Single(Card<ActivityReviewRevisitedCard>(review).Entries).FinishedDays);
        Assert.Equal(12 * 3600, Card<ActivityReviewComparisonCard>(review).PreviousAmount);

        var repeat = Card<ActivityReviewOnRepeatCard>(review);
        Assert.Equal(("Song 1", 8), (NameOf(review, repeat.TitleId), repeat.PlayCount));
        var songs = Assert.Single(review.Cards.OfType<ActivityReviewRankingCard>(), card => card.EntityKind == EntityKind.AudioTrack);
        Assert.Equal(ActivityReviewMeasure.Opened, songs.Measure);
        Assert.Equal([8, 7, 6], songs.Entries.Select(entry => entry.Amount));
    }

    [Fact]
    public async Task EveryTitleACardNamesIsCarriedOnceWithItsCreatorAndABorrowedCover() {
        var review = await FullLife().Year(2026);

        Assert.Equal(
            review.Cards.SelectMany(card => card.TitleReferences).Distinct().Order(),
            review.Titles.Select(title => title.Id).Order());
        var song = Assert.Single(review.Titles, title => title.Title == "Song 1");
        Assert.Equal("An Artist", song.Creator);
        Assert.NotNull(song.CoverUrl);
    }

    [Fact]
    public async Task TheSameHistoryAlwaysTellsTheSameStory() {
        var first = await FullLife().Year(2026);
        var second = await FullLife().Year(2026);

        Assert.Equal(System.Text.Json.JsonSerializer.Serialize<object[]>([.. first.Cards]), System.Text.Json.JsonSerializer.Serialize<object[]>([.. second.Cards]));
    }

    [Fact]
    public async Task OneMovieStillMakesAShortHonestReview() {
        var history = new ReviewHistory("2026-12-20T12:00:00Z");
        history.Play(history.Add(EntityKind.Movie, "Only Movie"), "2026-12-18T20:00:00Z", 110, finish: true);

        var review = await history.Between("2026-11-20T12:00:00Z", "2026-12-20T12:00:00Z");

        Assert.Equal(
            [typeof(ActivityReviewOpeningCard), typeof(ActivityReviewTotalCard), typeof(ActivityReviewFavoriteCard), typeof(ActivityReviewSummaryCard)],
            review.Cards.Select(card => card.GetType()));
        Assert.Empty(Card<ActivityReviewFavoriteCard>(review).Choices);
        Assert.Null(Card<ActivityReviewSummaryCard>(review).Archetype);
    }

    [Fact]
    public async Task APeriodWithoutActivityHasNoCards() {
        var review = await FullLife().Between("2024-01-01T00:00:00Z", "2024-02-01T00:00:00Z");

        Assert.Empty(review.Cards);
        Assert.Empty(review.Titles);
        Assert.Equal(31, review.TotalDays);
    }

    [Fact]
    public async Task MarkingASeasonWatchedIsNotAMarathonOrABusyDay() {
        var history = new ReviewHistory("2026-06-30T12:00:00Z");
        var series = history.Add(EntityKind.VideoSeries, "Series");
        for (var episode = 0; episode < 20; episode++) {
            history.Record(history.Add(EntityKind.VideoEpisode, $"Episode {episode}", series), ConsumptionEventKind.Completed, DateTimeOffset.Parse("2026-06-10T12:00:00Z"));
        }
        var movie = history.Add(EntityKind.Movie, "Movie");
        for (var day = 1; day <= 6; day++) history.Play(movie, $"2026-06-{day:00}T20:00:00Z", 30 + day);

        var review = await history.Between("2026-06-01T00:00:00Z", "2026-06-30T12:00:00Z");

        AssertNone<ActivityReviewMarathonCard>(review);
        Assert.Equal(new DateOnly(2026, 6, 6), Card<ActivityReviewBusiestDayCard>(review).Day);
        Assert.Equal(1, Card<ActivityReviewTotalCard>(review).TitleCount);
    }

    [Fact]
    public async Task GrowthIsNotClaimedAgainstAPeriodThatWasOnlyHalfRecorded() {
        var history = new ReviewHistory("2026-12-20T12:00:00Z");
        var movie = history.Add(EntityKind.Movie, "Movie");
        history.Play(movie, "2025-10-01T20:00:00Z", 300);
        history.Play(movie, "2026-05-01T20:00:00Z", 900);

        AssertNone<ActivityReviewComparisonCard>(await history.Year(2026));
    }

    [Fact]
    public async Task AnUnfinishedYearIsComparedWithTheSameDatesLastYear() {
        var history = new ReviewHistory("2026-06-15T12:00:00Z");
        var movie = history.Add(EntityKind.Movie, "Movie");
        history.Play(movie, "2025-01-02T20:00:00Z", 60);
        history.Play(movie, "2025-08-01T20:00:00Z", 600);
        history.Play(movie, "2026-02-01T20:00:00Z", 120);

        var comparison = Card<ActivityReviewComparisonCard>(await history.Year(2026));

        Assert.Equal(3600, comparison.PreviousAmount);
        Assert.Equal(new DateOnly(2025, 6, 15), comparison.PreviousLastDay);
    }

    [Fact]
    public async Task NewTitlesNeedEarlierHistoryToBeCalledNew() {
        ReviewHistory Watcher(params string[] before) {
            var history = new ReviewHistory("2026-06-30T12:00:00Z");
            var known = history.Add(EntityKind.Movie, "Known");
            foreach (var at in before.Append("2026-06-02T20:00:00Z")) history.Play(known, at, 60);
            for (var index = 0; index < 9; index++) history.Play(history.Add(EntityKind.Movie, $"New {index}"), $"2026-06-{index + 3:00}T20:00:00Z", 60);
            return history;
        }

        AssertNone<ActivityReviewDiscoveriesCard>(await Watcher().Between("2026-06-01T00:00:00Z", "2026-06-30T12:00:00Z"));
        var found = Card<ActivityReviewDiscoveriesCard>(await Watcher("2026-02-01T20:00:00Z").Between("2026-06-01T00:00:00Z", "2026-06-30T12:00:00Z"));
        Assert.Equal((9, 10), (found.NewCount, found.TitleCount));
    }

    [Fact]
    public async Task AReviewOfSkipsCountsSkipsAndClaimsNoHabit() {
        var history = new ReviewHistory("2026-06-30T12:00:00Z");
        var song = history.Add(EntityKind.AudioTrack, "Skipped Song");
        for (var day = 1; day <= 12; day++) history.Record(song, ConsumptionEventKind.Skipped, DateTimeOffset.Parse($"2026-06-{day:00}T10:00:00Z"));
        history.Play(history.Add(EntityKind.Movie, "Movie"), "2026-06-05T20:00:00Z", 100);

        var review = await history.Between("2026-06-01T00:00:00Z", "2026-06-30T12:00:00Z", ConsumptionEventKind.Skipped);

        Assert.Equal(ActivityReviewMeasure.Skipped, review.Measure);
        Assert.Equal(12, Card<ActivityReviewSummaryCard>(review).Amount);
        AssertNone<ActivityReviewFirstCard>(review);
        AssertNone<ActivityReviewArchetypeCard>(review);
    }

    [Fact]
    public async Task AllTimeOpensOnTheFirstActiveDay() {
        var review = await FullLife().Between("1970-01-01T00:00:00Z", "2026-12-20T12:00:00Z");

        Assert.Equal(new DateOnly(2025, 1, 5), review.FirstDay);
        AssertNone<ActivityReviewComparisonCard>(review);
        AssertNone<ActivityReviewDiscoveriesCard>(review);
    }

    [Theory]
    [InlineData("23:30", ActivityReviewArchetype.NightOwl)]
    [InlineData("06:00", ActivityReviewArchetype.EarlyBird)]
    [InlineData("14:00", ActivityReviewArchetype.Watcher)]
    public async Task TheHabitFollowsTheHoursOnTheViewersClock(string localTime, ActivityReviewArchetype expected) {
        var history = new ReviewHistory("2026-06-30T12:00:00Z", "America/New_York");
        for (var day = 1; day <= 8; day++) {
            history.Play(history.Add(EntityKind.Movie, $"Movie {day}"), $"2026-06-{day * 3:00}T{localTime}:00-04:00", 90);
        }

        var habit = Card<ActivityReviewArchetypeCard>(await history.Between("2026-06-01T04:00:00Z", "2026-06-30T12:00:00Z"));

        Assert.Equal(expected, habit.Archetype);
        Assert.Equal(1, habit.Share);
    }

    [Fact]
    public void EveryPeriodReachesTheDatabaseInUtc() {
        var calendar = ViewerCalendar.For("America/New_York");
        var now = DateTimeOffset.Parse("2026-12-20T12:00:00-05:00");
        var periods = new[] { ActivityReviewPeriod.ForYear(2026, calendar, now), ActivityReviewPeriod.Between(now.AddDays(-30), now, calendar) };

        Assert.All(periods.Concat(periods.Select(period => period.Previous(calendar))), period => {
            Assert.Equal(TimeSpan.Zero, period.From.Offset);
            Assert.Equal(TimeSpan.Zero, period.To.Offset);
        });
    }

    [Fact]
    public void ACalendarKeepsLocalMidnightAcrossDaylightSaving() {
        var calendar = ViewerCalendar.For("America/New_York");

        Assert.Equal(DateTimeOffset.Parse("2026-01-01T05:00:00Z"), calendar.StartOf(new DateOnly(2026, 1, 1)));
        Assert.Equal(DateTimeOffset.Parse("2026-07-01T04:00:00Z"), calendar.StartOf(new DateOnly(2026, 7, 1)));
        // An unknown zone keeps the fixed offset the browser sent.
        Assert.Equal(DateTimeOffset.Parse("2026-01-01T03:00:00Z"), ViewerCalendar.For("Not/AZone", -180).StartOf(new DateOnly(2026, 1, 1)));
    }
}
