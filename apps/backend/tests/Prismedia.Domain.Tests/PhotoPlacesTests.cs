using Prismedia.Domain.Media;

namespace Prismedia.Domain.Tests;

/// <summary>Trips, markers, and names all follow from nothing but when and where photos were taken.</summary>
public sealed class PhotoPlacesTests {
    private static readonly (double, double) Home = (51.45, -2.59);
    private static readonly (double, double) Work = (51.51, -0.13);
    private static readonly (double, double) Wanaka = (-44.70, 169.14);
    private static readonly (double, double) Tekapo = (-44.00, 170.48);
    private static readonly (double, double) Kyoto = (35.01, 135.77);

    [Fact]
    public void TripsAreSeveralDaysAwayFromEverydayPlaces() {
        var photos = new List<PhotoMoment>();
        for (var week = 0; week < 40; week++) {
            Take(photos, Home, new DateTime(2025, 1, 4).AddDays(week * 7), 2);
            if (week % 2 == 0) Take(photos, Work, new DateTime(2025, 1, 7).AddDays(week * 7), 3);
        }
        // Two days at one lake, a quiet day, two at another, and home again.
        Take(photos, Wanaka, new DateTime(2025, 5, 12), 6);
        Take(photos, Wanaka, new DateTime(2025, 5, 13), 2);
        Take(photos, Tekapo, new DateTime(2025, 5, 15), 5);
        Take(photos, Tekapo, new DateTime(2025, 5, 16), 1);
        // A day out is no trip, and neither is a weekend with a handful of photos.
        Take(photos, (50.37, -4.14), new DateTime(2025, 6, 3), 30);
        Take(photos, (48.86, 2.35), new DateTime(2025, 8, 5), 3);
        Take(photos, (48.86, 2.35), new DateTime(2025, 8, 6), 2);

        var trip = Assert.Single(PhotoTrips.Find(photos));

        Assert.Equal((new DateOnly(2025, 5, 12), new DateOnly(2025, 5, 16)), (trip.FirstDay, trip.LastDay));
        Assert.Equal([8, 6], trip.Stops.Select(stop => stop.PhotoCount));
        Assert.Equal(Tekapo.Item1, trip.Stops[1].Latitude, 0.01);
        Assert.True(trip.IsAway(Tekapo.Item1, Tekapo.Item2));
        Assert.False(trip.IsAway(Home.Item1, Home.Item2));
    }

    [Fact]
    public void HomeMovesWithThePerson() {
        var photos = new List<PhotoMoment>();
        for (var week = 0; week < 52; week++) Take(photos, Home, new DateTime(2020, 1, 4).AddDays(week * 7), 2);
        for (var week = 0; week < 52; week++) Take(photos, Kyoto, new DateTime(2023, 1, 7).AddDays(week * 7), 2);
        // Visiting the old home after the move is a trip.
        Take(photos, Home, new DateTime(2023, 7, 10), 9);
        Take(photos, Home, new DateTime(2023, 7, 11), 9);

        Assert.Equal(new DateOnly(2023, 7, 10), Assert.Single(PhotoTrips.Find(photos)).FirstDay);
        Assert.Empty(PhotoTrips.Find(photos.Take(4)));
    }

    [Fact]
    public void MarkersSplitAsTheMapComesCloserAndTheirAreasHoldEveryPhoto() {
        (double, double)[] photos = [Wanaka, (-44.71, 169.15), (-44.6931, 169.13212345), Tekapo, (-43.99, 170.47), Home];

        var world = PhotoMapGroups.At(photos, 1);
        var region = PhotoMapGroups.At(photos, 8);

        Assert.Equal(2, world.Count);
        Assert.Equal(3, region.Count);
        Assert.Equal([3, 2, 1], region
            .Select(group => photos.Count(photo => group.Area.Contains(photo.Item1, photo.Item2)))
            .OrderDescending());
        Assert.All(region, group => Assert.Equal(group.Area, GeoArea.Parse(group.Area.ToString())));
    }

    [Fact]
    public void AreasCrossTheDateLineTheShortWay() {
        var pacific = GeoArea.Around([(-17.7, 177.4), (-13.8, -171.8)]);

        Assert.True(pacific.CrossesDateLine);
        Assert.True(pacific.Contains(-15, 179.9));
        Assert.False(pacific.Contains(-15, 0));
    }

    [Fact]
    public void NamesCoverMostOfThePhotos() {
        var wanaka = new PlaceName("Wanaka", "Otago", "New Zealand");
        var queenstown = new PlaceName("Queenstown", "Otago", "New Zealand");
        var tekapo = new PlaceName(null, "Canterbury", "New Zealand");
        var nelson = new PlaceName("Nelson", "Nelson", "New Zealand");
        var paris = new PlaceName("Paris", "Île-de-France", "France");

        Assert.Equal("Wanaka", PlaceName.Covering([(wanaka, 9), (queenstown, 1)]));
        Assert.Equal("Otago", PlaceName.Covering([(wanaka, 6), (queenstown, 4)]));
        Assert.Equal("Otago and Canterbury", PlaceName.Covering([(wanaka, 5), (tekapo, 5)]));
        Assert.Equal("New Zealand", PlaceName.Covering([(wanaka, 4), (tekapo, 3), (nelson, 3)]));
        Assert.Equal("France and New Zealand", PlaceName.Covering([(wanaka, 5), (paris, 5)]));
        // A city and the towns around it share a region, even when it has the name of the city.
        Assert.Equal("Porto", PlaceName.Covering(
            [(new PlaceName("Porto", "Porto", "Portugal"), 5), (new PlaceName("Gaia", "Porto", "Portugal"), 5)]));
        Assert.Null(PlaceName.Covering([]));

        Assert.Equal("Wanaka and Queenstown", PlaceName.Journey([(wanaka, 4), (queenstown, 6)]));
        Assert.Equal("Canterbury, New Zealand", PlaceName.Journey([(tekapo, 9), (wanaka, 2)]));
    }

    private static void Take(List<PhotoMoment> photos, (double Latitude, double Longitude) place, DateTime day, int count) {
        for (var shot = 0; shot < count; shot++) {
            photos.Add(new PhotoMoment(day.AddHours(9).AddMinutes(shot * 7), place.Latitude + shot * 0.001, place.Longitude));
        }
    }
}
