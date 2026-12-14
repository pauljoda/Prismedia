namespace Prismedia.Domain.Media;

/// <summary>What a location is called, from the nearest town up to the country.</summary>
/// <param name="Town">Nearest town or city, or null when none is close.</param>
/// <param name="Region">State, province, or other first division of the country, when known.</param>
/// <param name="Country">Country.</param>
public sealed record PlaceName(string? Town, string? Region, string Country) {
    #region Static Variables

    /// <summary>Longest name a person can give to a town or trip.</summary>
    public const int MaximumLength = 200;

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
    /// Finds the most exact name that covers most of the given photos: their town, then their region or two of
    /// them, then their country.
    /// </summary>
    /// <param name="places">Places with the number of photos taken in each.</param>
    /// <returns>The name, or null when there are no places.</returns>
    public static string? Covering(IReadOnlyCollection<(PlaceName Place, int Photos)> places) =>
        MainTown(places)?.Town ??
        Main(places, InRegion) ??
        // Two neighboring regions say more than a whole country.
        (places.Select(entry => entry.Place.Country).Distinct().Count() == 1 ? Pair(places, InRegion) : null) ??
        Countries(places);

    /// <summary>Finds the town that covers most of the given photos, when one does.</summary>
    /// <param name="places">Places with the number of photos taken in each.</param>
    public static PlaceName? MainTown(IReadOnlyCollection<(PlaceName Place, int Photos)> places) => MainPart(places, InTown);

    /// <summary>
    /// Names a journey. Unlike <see cref="Covering"/> it can name two towns, and it adds the country to a region.
    /// </summary>
    /// <param name="places">Places with the number of photos taken in each, in the order they were visited.</param>
    /// <returns>The name, or null when there are no places.</returns>
    public static string? Journey(IReadOnlyCollection<(PlaceName Place, int Photos)> places) {
        if (MainTown(places) is { Town: { } town }) return town;

        if (Pair(places, InTown) is { } towns) return towns;
        return Main(places, InRegion) is { } region &&
            places.First(entry => entry.Place.Region == region).Place.Country is var country && country != region
                ? $"{region}, {country}"
                : Countries(places);
    }

    private static string? Countries(IReadOnlyCollection<(PlaceName Place, int Photos)> places) {
        if (places.Count == 0) return null;
        var shares = Shares(places, InCountry).ToArray();
        if (shares[0].Share >= MainShare) return shares[0].Name;
        var countries = shares.Select(entry => entry.Name).ToArray();
        return countries.Length <= MaximumCountries
            ? $"{string.Join(", ", countries[..^1])} and {countries[^1]}"
            : $"{countries.Length} countries";
    }

    private static string? Main(IReadOnlyCollection<(PlaceName Place, int Photos)> places, Func<PlaceName, PlaceName?> part) =>
        MainPart(places, part) is { } main ? main.Town ?? main.Region ?? main.Country : null;

    private static PlaceName? MainPart(IReadOnlyCollection<(PlaceName Place, int Photos)> places, Func<PlaceName, PlaceName?> part) =>
        Shares(places, part).FirstOrDefault() is { Share: >= MainShare } main ? main.Part : null;

    /// <summary>The two most common names of one kind, when they cover most photos together.</summary>
    private static string? Pair(IReadOnlyCollection<(PlaceName Place, int Photos)> places, Func<PlaceName, PlaceName?> part) {
        var pair = Shares(places, part).Take(2).ToArray();
        return pair.Length == 2 && pair[0].Name != pair[1].Name &&
            pair[1].Share >= NamedShare && pair.Sum(entry => entry.Share) >= MainShare
            ? string.Join(" and ", pair
                .OrderBy(entry => places.TakeWhile(other => part(other.Place) != entry.Part).Count())
                .Select(entry => entry.Name))
            : null;
    }

    /// <summary>The names of one kind with the share of all photos each covers, largest first.</summary>
    private static IEnumerable<(PlaceName Part, string Name, double Share)> Shares(
        IReadOnlyCollection<(PlaceName Place, int Photos)> places,
        Func<PlaceName, PlaceName?> part) {
        var total = places.Sum(entry => entry.Photos);
        return places
            // Grouping keeps what a name belongs to, as places of the same name in different regions are different places.
            .GroupBy(entry => part(entry.Place))
            .Where(group => group.Key is not null)
            .Select(group => (
                Part: group.Key!,
                Name: group.Key!.Town ?? group.Key.Region ?? group.Key.Country,
                Share: group.Sum(entry => entry.Photos) / (double)total))
            .OrderByDescending(entry => entry.Share)
            .ThenBy(entry => entry.Name, StringComparer.Ordinal);
    }

    private static PlaceName? InTown(PlaceName place) => place.Town is null ? null : place;

    private static PlaceName? InRegion(PlaceName place) => place.Region is null ? null : place with { Town = null };

    private static PlaceName InCountry(PlaceName place) => place with { Town = null, Region = null };

    #endregion
}
