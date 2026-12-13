namespace Prismedia.Domain.Media;

/// <summary>What a location is called, from the nearest town up to the country.</summary>
/// <param name="Town">Nearest town or city, or null when none is close.</param>
/// <param name="Region">State, province, or other first division of the country, when known.</param>
/// <param name="Country">Country.</param>
public sealed record PlaceName(string? Town, string? Region, string Country) {
    #region Static Variables

    /// <summary>Share of photos a name has to cover to stand for all of them.</summary>
    private const double MainShare = 0.75;

    /// <summary>Share of photos a place needs to be named beside another one.</summary>
    private const double NamedShare = 0.2;

    /// <summary>Most countries listed by name.</summary>
    private const int MaximumCountries = 3;

    #endregion

    #region Actions - Naming

    /// <summary>The name with everything known, from small to large.</summary>
    public override string ToString() =>
        string.Join(", ", new[] { Town, Region == Town ? null : Region, Country }.OfType<string>().Distinct());

    /// <summary>
    /// Finds the most exact name that covers most of the given photos: their town, then their region, then
    /// their country.
    /// </summary>
    /// <param name="places">Places with the number of photos taken in each.</param>
    /// <returns>The name, or null when there are no places.</returns>
    public static string? Covering(IReadOnlyCollection<(PlaceName Place, int Photos)> places) =>
        Main(places, place => place.Town) ?? Main(places, place => place.Region) ?? Countries(places);

    /// <summary>
    /// Names a journey. Unlike <see cref="Covering"/> it can name two towns, and it adds the country to a region.
    /// </summary>
    /// <param name="places">Places with the number of photos taken in each, in the order they were visited.</param>
    /// <returns>The name, or null when there are no places.</returns>
    public static string? Journey(IReadOnlyCollection<(PlaceName Place, int Photos)> places) {
        if (Main(places, place => place.Town) is { } town) return town;

        var towns = Shares(places, place => place.Town).Take(2).ToArray();
        if (towns.Length == 2 && towns[1].Share >= NamedShare && towns.Sum(entry => entry.Share) >= MainShare) {
            return string.Join(" and ", towns
                .Select(entry => entry.Name)
                .OrderBy(name => places.TakeWhile(entry => entry.Place.Town != name).Count()));
        }
        return Main(places, place => place.Region) is { } region &&
            places.First(entry => entry.Place.Region == region).Place.Country is var country && country != region
                ? $"{region}, {country}"
                : Countries(places);
    }

    private static string? Countries(IReadOnlyCollection<(PlaceName Place, int Photos)> places) {
        if (places.Count == 0) return null;
        var shares = Shares(places, place => place.Country).ToArray();
        if (shares[0].Share >= MainShare) return shares[0].Name;
        var countries = shares.Select(entry => entry.Name).ToArray();
        return countries.Length <= MaximumCountries
            ? $"{string.Join(", ", countries[..^1])} and {countries[^1]}"
            : $"{countries.Length} countries";
    }

    private static string? Main(IReadOnlyCollection<(PlaceName Place, int Photos)> places, Func<PlaceName, string?> part) =>
        Shares(places, part).FirstOrDefault() is { Share: >= MainShare } main ? main.Name : null;

    /// <summary>The names of one kind with the share of all photos each covers, largest first.</summary>
    private static IEnumerable<(string Name, double Share)> Shares(
        IReadOnlyCollection<(PlaceName Place, int Photos)> places,
        Func<PlaceName, string?> part) {
        var total = places.Sum(entry => entry.Photos);
        return places
            // Places of the same name in different regions are different places.
            .GroupBy(entry => (Name: part(entry.Place), Wider: part(entry.Place) == entry.Place.Town ? entry.Place.Region : null, entry.Place.Country))
            .Where(group => group.Key.Name is not null)
            .Select(group => (Name: group.Key.Name!, Share: group.Sum(entry => entry.Photos) / (double)total))
            .OrderByDescending(entry => entry.Share)
            .ThenBy(entry => entry.Name, StringComparer.Ordinal);
    }

    #endregion
}
