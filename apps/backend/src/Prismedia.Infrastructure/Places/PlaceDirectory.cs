using System.Globalization;
using System.IO.Compression;
using System.Text;
using Prismedia.Application.Places;
using Prismedia.Domain.Media;

namespace Prismedia.Infrastructure.Places;

/// <summary>
/// The towns of the world from the list that ships with the server. The list is read when it is first needed
/// and then stays in memory.
/// </summary>
public sealed class PlaceDirectory : IPlaceDirectory {
    #region Static Variables

    /// <summary>Farthest a town lends its name beyond its own edge.</summary>
    private const double TownKilometers = 30;

    /// <summary>Farthest a region and country are told from the nearest town. Beyond it is the open sea.</summary>
    private const double RegionKilometers = 250;

    /// <summary>People per square kilometer assumed when guessing how far a town spreads.</summary>
    private const double TownDensity = 2500;

    /// <summary>Digits after the point in the coordinates of a town, which is about ten meters.</summary>
    private const int CoordinatePrecision = 4;

    private const double TownSquareDegrees = 0.5;
    private const double RegionSquareDegrees = 2;

    #endregion

    #region Variables

    private readonly Lazy<Index> _index = new(Load);

    #endregion

    #region Actions - Lookup

    /// <inheritdoc />
    public PlaceName? Find(double latitude, double longitude) {
        var index = _index.Value;
        var parallel = Math.Cos(double.DegreesToRadians(latitude));
        var (nearest, score) = (-1, double.MaxValue);
        foreach (var candidate in index.TownsAround(latitude, longitude)) {
            ref readonly var town = ref index.Towns[candidate];
            var distance = town.DistanceFrom(latitude, longitude, parallel);
            // Inside several towns at once, the one whose center is relatively closest wins, so that a suburb
            // keeps its own name without every street of a city going to a village beside it.
            var candidateScore = distance <= town.Reach ? distance / town.Reach - 1 : distance - town.Reach;
            if (candidateScore < score) (nearest, score) = (candidate, candidateScore);
        }
        if (nearest >= 0 && score <= TownKilometers) return index.NameOf(nearest);

        (nearest, score) = (-1, double.MaxValue);
        foreach (var candidate in index.TownsInRegionOf(latitude, longitude, parallel)) {
            var distance = index.Towns[candidate].DistanceFrom(latitude, longitude, parallel);
            if (distance < score) (nearest, score) = (candidate, distance);
        }
        return nearest >= 0 && score <= RegionKilometers ? index.NameOf(nearest) with { Town = null } : null;
    }

    /// <inheritdoc />
    public KnownTown? Find(PlaceName name) {
        var index = _index.Value;
        // Towns are listed by size.
        for (var town = 0; town < index.Towns.Length; town++) {
            if (index.IsCalled(town, name)) return index.Describe(town);
        }
        return null;
    }

    /// <inheritdoc />
    public IReadOnlyList<KnownTown> Search(string text, int limit) {
        var parts = text.Split(',', 2, StringSplitOptions.TrimEntries);
        var name = Fold(parts[0]);
        if (name.Length == 0) return [];

        var wider = parts.Length > 1 ? Fold(parts[1]) : string.Empty;
        var index = _index.Value;
        // Towns are listed by size, so each kind of match keeps the largest first.
        var matches = new[] { new List<int>(), new List<int>(), new List<int>() };
        for (var town = 0; town < index.Towns.Length && matches[0].Count < limit; town++) {
            var candidate = index.FoldedNames[town];
            var kind = candidate.IndexOf(name, StringComparison.OrdinalIgnoreCase) switch {
                0 when candidate.Length == name.Length => 0,
                0 => 1,
                > 0 and var at when !char.IsLetterOrDigit(candidate[at - 1]) => 2,
                _ => -1
            };
            if (kind < 0 || matches[kind].Count >= limit) continue;
            if (wider.Length > 0 && index.NameOf(town) is var full &&
                !Fold(full.Region ?? string.Empty).StartsWith(wider, StringComparison.OrdinalIgnoreCase) &&
                !Fold(full.Country).StartsWith(wider, StringComparison.OrdinalIgnoreCase)) {
                continue;
            }
            matches[kind].Add(town);
        }
        return matches
            .SelectMany(kind => kind)
            .Take(limit)
            .Select(index.Describe)
            .ToArray();
    }

    #endregion

    #region Actions - Loading

    private static Index Load() {
        var regions = ReadLines("regions.tsv.gz").ToDictionary(fields => fields[0], fields => fields[1]);
        var countries = ReadLines("countries.tsv.gz").ToDictionary(fields => fields[0], fields => fields[1]);
        var names = new List<string>();
        var folded = new List<string>();
        var areas = new List<(string? Region, string Country)>();
        var areaIndexes = new Dictionary<string, int>();
        var towns = new List<Town>();
        foreach (var fields in ReadLines("places.tsv.gz")) {
            var key = $"{fields[1]}.{fields[2]}";
            if (!areaIndexes.TryGetValue(key, out var area)) {
                areaIndexes[key] = area = areas.Count;
                areas.Add((regions.GetValueOrDefault(key), countries.GetValueOrDefault(fields[1], fields[1])));
            }
            names.Add(fields[0]);
            folded.Add(Fold(fields[0]));
            towns.Add(new Town(
                float.Parse(fields[3], CultureInfo.InvariantCulture),
                float.Parse(fields[4], CultureInfo.InvariantCulture),
                (float)Math.Max(1, Math.Sqrt(double.Parse(fields[5], CultureInfo.InvariantCulture) / TownDensity / Math.PI)),
                area));
        }
        return new Index([.. towns], [.. names], [.. folded], [.. areas]);
    }

    private static IEnumerable<string[]> ReadLines(string file) {
        using var stream = typeof(PlaceDirectory).Assembly.GetManifestResourceStream(typeof(PlaceDirectory), $"Data.{file}")
            ?? throw new InvalidOperationException($"The place list {file} is missing from the build.");
        using var reader = new StreamReader(new GZipStream(stream, CompressionMode.Decompress), Encoding.UTF8);
        while (reader.ReadLine() is { } line) yield return line.Split('\t');
    }

    /// <summary>Drops accents, so that names can be typed on any keyboard.</summary>
    private static string Fold(string text) {
        if (Ascii.IsValid(text)) return text;
        var plain = new StringBuilder(text.Length);
        foreach (var character in text.Normalize(NormalizationForm.FormD)) {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            plain.Append(character switch {
                'ø' => 'o', 'Ø' => 'O', 'ł' => 'l', 'Ł' => 'L', 'đ' => 'd', 'Đ' => 'D', 'ı' => 'i',
                '‘' or '’' or 'ʻ' or 'ʼ' => '\'',
                _ => character
            });
        }
        return plain.Replace("ß", "ss").Replace("æ", "ae").Replace("Æ", "Ae").Replace("œ", "oe").ToString();
    }

    private readonly record struct Town(float Latitude, float Longitude, float Reach, int Area) {
        /// <summary>Distance in kilometers, precise enough for the short distances that matter here.</summary>
        public double DistanceFrom(double latitude, double longitude, double parallel) {
            var north = latitude - Latitude;
            var east = Math.Abs(longitude - Longitude);
            if (east > 180) east = 360 - east;
            east *= parallel;
            return Math.Sqrt(north * north + east * east) * GeoDistance.KilometersPerDegree;
        }
    }

    private sealed class Index {
        private readonly string[] _names;
        private readonly (string? Region, string Country)[] _areas;
        /// <summary>For each square, every town that could lend its name to a location inside it.</summary>
        private readonly Dictionary<(int, int), List<int>> _towns = [];
        /// <summary>For each square, the towns inside it.</summary>
        private readonly Dictionary<(int, int), List<int>> _regions = [];

        public Index(Town[] towns, string[] names, string[] foldedNames, (string? Region, string Country)[] areas) {
            Towns = towns;
            FoldedNames = foldedNames;
            _names = names;
            _areas = areas;
            for (var index = 0; index < towns.Length; index++) {
                var town = towns[index];
                foreach (var square in SquaresAround(town.Latitude, town.Longitude, TownKilometers + town.Reach, TownSquareDegrees)) {
                    Add(_towns, square, index);
                }
                Add(_regions, SquareOf(town.Latitude, town.Longitude, RegionSquareDegrees), index);
            }
        }

        public Town[] Towns { get; }

        public string[] FoldedNames { get; }

        public PlaceName NameOf(int town) {
            var (region, country) = _areas[Towns[town].Area];
            return new PlaceName(_names[town], region, country);
        }

        public bool IsCalled(int town, PlaceName name) => _names[town] == name.Town && NameOf(town) == name;

        public KnownTown Describe(int town) => new(
            NameOf(town),
            Math.Round(Towns[town].Latitude, CoordinatePrecision),
            Math.Round(Towns[town].Longitude, CoordinatePrecision));

        public IReadOnlyList<int> TownsAround(double latitude, double longitude) =>
            _towns.GetValueOrDefault(SquareOf(latitude, longitude, TownSquareDegrees)) ?? (IReadOnlyList<int>)[];

        public IEnumerable<int> TownsInRegionOf(double latitude, double longitude, double parallel) =>
            SquaresAround(latitude, longitude, RegionKilometers, RegionSquareDegrees)
                .SelectMany(square => _regions.GetValueOrDefault(square) ?? (IEnumerable<int>)[]);

        private static void Add(Dictionary<(int, int), List<int>> squares, (int, int) square, int town) {
            if (!squares.TryGetValue(square, out var members)) squares[square] = members = [];
            members.Add(town);
        }

        private static (int, int) SquareOf(double latitude, double longitude, double side) =>
            ((int)Math.Floor(latitude / side), Wrap((int)Math.Floor(longitude / side), side));

        private static IEnumerable<(int, int)> SquaresAround(double latitude, double longitude, double kilometers, double side) {
            var north = kilometers / GeoDistance.KilometersPerDegree;
            // Near the poles a circle reaches around the whole world.
            var east = Math.Min(180 - side, north / Math.Max(0.01, Math.Cos(double.DegreesToRadians(Math.Min(89, Math.Abs(latitude) + north)))));
            for (var y = (int)Math.Floor((latitude - north) / side); y <= (int)Math.Floor((latitude + north) / side); y++) {
                for (var x = (int)Math.Floor((longitude - east) / side); x <= (int)Math.Floor((longitude + east) / side); x++) {
                    yield return (y, Wrap(x, side));
                }
            }
        }

        /// <summary>Continues on the other side of the 180th meridian.</summary>
        private static int Wrap(int column, double side) {
            var columns = (int)(360 / side);
            return ((column + columns / 2) % columns + columns) % columns - columns / 2;
        }
    }

    #endregion
}
