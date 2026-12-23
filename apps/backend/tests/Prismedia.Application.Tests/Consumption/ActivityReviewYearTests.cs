using Prismedia.Domain.Entities;

namespace Prismedia.Application.Tests.Consumption;

/// <summary>Which years are put first and which are offered, on the viewer's own calendar.</summary>
public sealed class ActivityReviewYearTests {
    private static ReviewHistory ViewerSince(string firstPlay, string now, string timeZone = "UTC", params string[] others) {
        var history = new ReviewHistory(now, timeZone);
        var movie = history.Add(EntityKind.Movie, "Movie");
        foreach (var at in others.Prepend(firstPlay)) history.Play(movie, at, 90);
        return history;
    }

    [Theory]
    [InlineData("2026-10-31T23:59:59Z", null, new[] { 2025, 2024 })]
    [InlineData("2026-11-01T00:00:00Z", 2026, new[] { 2025, 2024 })]
    [InlineData("2026-12-31T23:59:59Z", 2026, new[] { 2025, 2024 })]
    [InlineData("2027-01-01T00:00:00Z", 2026, new[] { 2025, 2024 })]
    [InlineData("2027-01-31T23:59:59Z", 2026, new[] { 2025, 2024 })]
    [InlineData("2027-02-01T00:00:00Z", null, new[] { 2026, 2025, 2024 })]
    public async Task OnlyNovemberDecemberAndJanuaryPutAYearFirst(string now, int? promoted, int[] earlier) {
        var years = await ViewerSince("2024-05-01T12:00:00Z", now, "UTC", "2025-05-01T12:00:00Z", "2026-05-01T12:00:00Z").Years();

        Assert.Equal(promoted, years.Promoted);
        Assert.Equal(earlier, years.Earlier);
    }

    [Theory]
    [InlineData("America/Los_Angeles", null)]
    [InlineData("Pacific/Auckland", 2026)]
    public async Task ThePromotionStartsWhenNovemberStartsForTheViewer(string timeZone, int? promoted) {
        var years = await ViewerSince("2026-05-01T12:00:00Z", "2026-10-31T20:00:00Z", timeZone).Years();

        Assert.Equal(promoted, years.Promoted);
    }

    [Fact]
    public async Task YearsWithoutActivityAreNeitherPromotedNorOffered() {
        var years = await ViewerSince("2023-05-01T12:00:00Z", "2026-12-10T12:00:00Z", "UTC", "2025-05-01T12:00:00Z").Years();

        Assert.Null(years.Promoted);
        Assert.Equal([2025, 2023], years.Earlier);
    }

    [Fact]
    public async Task ANewYearsActivityIsNotSuggestedInJanuary() {
        var years = await ViewerSince("2027-01-02T12:00:00Z", "2027-01-10T12:00:00Z").Years();

        Assert.Null(years.Promoted);
        Assert.Empty(years.Earlier);
    }

    [Fact]
    public async Task NobodyIsOfferedAYearBeforeTheyHaveAnyHistory() {
        var years = await new ReviewHistory("2026-12-10T12:00:00Z").Years();

        Assert.Null(years.Promoted);
        Assert.Empty(years.Earlier);
    }

    [Theory]
    [InlineData("America/New_York", 2025)]
    [InlineData("UTC", 2026)]
    public async Task NewYearsEveBelongsToTheYearTheViewerWasLiving(string timeZone, int year) {
        // Ten in the evening on December 31 in New York is already January 1 in UTC.
        var history = ViewerSince("2026-01-01T03:00:00Z", "2026-06-01T12:00:00Z", timeZone);

        Assert.NotEmpty((await history.Year(year)).Cards);
        Assert.Empty((await history.Year(year == 2025 ? 2026 : 2025)).Cards);
    }
}
