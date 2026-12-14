using Prismedia.Domain.Media;

namespace Prismedia.Application.Places;

/// <summary>Names locations, and lets people call towns something else.</summary>
public sealed class PlaceNameService(IPlaceDirectory towns, ITownNameStore names) {
    /// <summary>Opens the towns of the world with the names people gave them.</summary>
    public async Task<NamedPlaceDirectory> OpenAsync(CancellationToken cancellationToken) =>
        new(towns, await names.ListAsync(cancellationToken));

    /// <summary>Gives every town that goes by a name another one.</summary>
    /// <param name="place">The town, as it is called now.</param>
    /// <param name="name">What to call it, or null to go back to the name that ships with the server.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>Whether there is such a town.</returns>
    public async Task<bool> RenameAsync(PlaceName place, string? name, CancellationToken cancellationToken) {
        var originals = (await OpenAsync(cancellationToken)).OriginalsOf(place);
        if (originals.Count == 0) return false;

        await names.SaveAsync(
            originals.ToDictionary(original => original, original => name == original.Town ? null : name), cancellationToken);
        return true;
    }
}
