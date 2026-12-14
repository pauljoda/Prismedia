using Prismedia.Domain.Media;

namespace Prismedia.Application.Places;

/// <summary>The towns of the world, called what people here call them.</summary>
/// <param name="towns">Towns with the names that ship with the server.</param>
/// <param name="names">Names people gave, by the name that ships with the server.</param>
public sealed class NamedPlaceDirectory(IPlaceDirectory towns, IReadOnlyDictionary<PlaceName, string> names) : IPlaceDirectory {
    #region Actions - Lookup

    /// <inheritdoc />
    public PlaceName? Find(double latitude, double longitude) =>
        towns.Find(latitude, longitude) is { } place ? Call(place) : null;

    /// <inheritdoc />
    public KnownTown? Find(PlaceName name) =>
        OriginalsOf(name).Select(towns.Find).OfType<KnownTown>().FirstOrDefault() is { } town ? town with { Name = name } : null;

    /// <inheritdoc />
    public IReadOnlyList<KnownTown> Search(string text, int limit) {
        var found = towns.Search(text, limit);
        var parts = text.Split(',', 2, StringSplitOptions.TrimEntries);
        var wider = parts.Length > 1 ? parts[1] : string.Empty;
        var given = parts[0].Length == 0
            ? []
            : names
                .Where(entry => entry.Value.Contains(parts[0], StringComparison.CurrentCultureIgnoreCase) &&
                    (StartsWith(entry.Key.Region, wider) || StartsWith(entry.Key.Country, wider)))
                .Select(entry => towns.Find(entry.Key))
                .OfType<KnownTown>()
                // A town that has always been called this stands for the others.
                .Where(town => found.All(other => other.Name != Call(town.Name)));
        return given
            .Concat(found)
            .Select(town => town with { Name = Call(town.Name) })
            .DistinctBy(town => town.Name)
            .Take(limit)
            .ToArray();
    }

    /// <summary>Whether a person gave the town this name.</summary>
    public bool IsGiven(PlaceName name) => names.Any(entry => Call(entry.Key) == name);

    /// <summary>
    /// Finds the towns that go by a name, with the names that ship with the server. There are several when
    /// someone gave one town the name of another.
    /// </summary>
    public IReadOnlyList<PlaceName> OriginalsOf(PlaceName name) {
        var originals = names.Keys.Where(original => Call(original) == name).ToList();
        if (!names.ContainsKey(name) && towns.Find(name) is not null) originals.Insert(0, name);
        return originals;
    }

    private static bool StartsWith(string? name, string text) =>
        name?.StartsWith(text, StringComparison.CurrentCultureIgnoreCase) == true;

    private PlaceName Call(PlaceName place) =>
        names.TryGetValue(place, out var name) ? place with { Town = name } : place;

    #endregion
}
