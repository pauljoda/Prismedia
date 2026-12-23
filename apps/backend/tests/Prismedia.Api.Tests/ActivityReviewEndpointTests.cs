using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Prismedia.Application.Consumption;
using Prismedia.Application.Consumption.Reviews;
using Prismedia.Contracts.Consumption;
using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;

namespace Prismedia.Api.Tests;

public sealed class ActivityReviewEndpointTests {
    [Fact]
    public async Task EachCardIsSentWithItsKind() {
        using var factory = CreateFactory(new CapturingReviews());
        using var client = factory.CreateAuthenticatedClient();

        var review = await client.GetFromJsonAsync<JsonElement>("/api/consumption/review?year=2024");

        var card = Assert.Single(review.GetProperty("cards").EnumerateArray());
        Assert.Equal(ActivityReviewCardKind.Streak.ToCode(), card.GetProperty("kind").GetString());
        Assert.Equal(4, card.GetProperty("length").GetInt32());
        Assert.False(card.TryGetProperty("titleReferences", out _));
    }

    [Fact]
    public async Task TheOpenWindowItsFiltersAndTheViewersZoneReachTheReview() {
        var reviews = new CapturingReviews();
        using var factory = CreateFactory(reviews);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(
            "/api/consumption/review?from=2026-01-10T05:00:00Z&to=2026-02-09T05:00:00Z&kind=movie&eventKind=completed&hideNsfw=true&timeZone=America/New_York");

        response.EnsureSuccessStatusCode();
        Assert.Equal(new ActivityReviewFilter(EntityKind.Movie, ConsumptionEventKind.Completed, true), reviews.Filter);
        Assert.Equal(DateTimeOffset.Parse("2026-01-10T05:00:00Z"), reviews.From);
        Assert.Equal(new DateOnly(2026, 1, 10), reviews.FirstDay);
    }

    [Theory]
    [InlineData("year=3000")]
    [InlineData("from=2026-02-09T05:00:00Z&to=2026-01-10T05:00:00Z")]
    public async Task APeriodThatCannotHaveHappenedIsRefused(string query) {
        using var factory = CreateFactory(new CapturingReviews());
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync($"/api/consumption/review?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ApiProblemCodes.InvalidConsumptionStatisticsWindow, (await response.Content.ReadFromJsonAsync<ApiProblem>())!.Code);
    }

    private static WebApplicationFactory<Program> CreateFactory(IActivityReviewService reviews) =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => {
                services.RemoveAll<IActivityReviewService>();
                services.AddSingleton(reviews);
            }))
            .WithTestAuth();

    private sealed class CapturingReviews : IActivityReviewService {
        public ActivityReviewFilter? Filter { get; private set; }

        public DateTimeOffset From { get; private set; }

        public DateOnly FirstDay { get; private set; }

        public Task<ActivityReviewResponse> ReviewYearAsync(int year, ViewerCalendar calendar, ActivityReviewFilter filter, CancellationToken cancellationToken) =>
            Task.FromResult(Review(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31)));

        public Task<ActivityReviewResponse> ReviewAsync(
            DateTimeOffset from, DateTimeOffset to, ViewerCalendar calendar, ActivityReviewFilter filter, CancellationToken cancellationToken) {
            (Filter, From, FirstDay) = (filter, from, calendar.Day(from));
            return Task.FromResult(Review(calendar.Day(from), calendar.Day(to)));
        }

        public Task<ActivityReviewYearsResponse> GetYearsAsync(ViewerCalendar calendar, bool hideNsfw, CancellationToken cancellationToken) =>
            Task.FromResult(new ActivityReviewYearsResponse(null, []));

        private static ActivityReviewResponse Review(DateOnly first, DateOnly last) => new(
            first.Year, first, last, 1, ActivityReviewMeasure.Time, null, null, [new ActivityReviewStreakCard(first, last, 4, 9, [])], []);
    }
}
