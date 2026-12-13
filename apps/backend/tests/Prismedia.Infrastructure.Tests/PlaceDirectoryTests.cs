using System.IO.Compression;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Places;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Names and tiles come from files built into the server, so these read the real ones.</summary>
public sealed class PlaceDirectoryTests {
    private static readonly PlaceDirectory Places = new();

    [Theory]
    [InlineData(48.8584, 2.2945, "Paris", "France")]
    [InlineData(48.8638, 2.4485, "Montreuil", "France")]
    [InlineData(-44.6943, 169.1417, "Wanaka", "New Zealand")]
    [InlineData(64.1466, -21.9426, "Reykjavík", "Iceland")]
    [InlineData(-16.5, -179.99, null, "Fiji")]
    [InlineData(-44.6414, 167.8974, null, "New Zealand")]
    public void LocationsAreNamedByTheTownTheyBelongTo(double latitude, double longitude, string? town, string country) {
        var place = Places.Find(latitude, longitude);

        Assert.Equal((town, country), (place?.Town, place?.Country));
        Assert.NotNull(place?.Region);
    }

    [Fact]
    public void TheOpenSeaHasNoName() => Assert.Null(Places.Find(-40, -120));

    [Theory]
    [InlineData("paris", "Paris", "France")]
    [InlineData("Paris, texas", "Paris", "United States")]
    [InlineData("reykjavik", "Reykjavík", "Iceland")]
    [InlineData("zürich", "Zürich", "Switzerland")]
    [InlineData("tromso", "Tromsø", "Norway")]
    public void TownsAreFoundHoweverTheyAreTyped(string text, string town, string country) {
        var best = Places.Search(text, 5)[0];

        Assert.Equal((town, country), (best.Name.Town, best.Name.Country));
        Assert.Empty(Places.Search("  ", 5));
    }

    [Fact]
    public void TilesAreReadByTheirPosition() {
        var tiles = new MapTileStore();

        foreach (var layer in Enum.GetValues<MapLayer>()) {
            var tile = tiles.Read(layer, 6, 33, 22);
            Assert.NotNull(tile);
            using var content = new GZipStream(new MemoryStream(tile.Value.ToArray()), CompressionMode.Decompress);
            Assert.NotEqual(-1, content.ReadByte());
            Assert.Null(tiles.Read(layer, 6, 64, 0));
        }
        // The middle of the Pacific.
        Assert.Null(tiles.Read(MapLayer.Outlines, 6, 8, 38));
    }
}
