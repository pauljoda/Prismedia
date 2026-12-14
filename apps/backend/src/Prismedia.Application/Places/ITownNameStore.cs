using Prismedia.Domain.Media;

namespace Prismedia.Application.Places;

/// <summary>Remembers what people call towns instead of the names that ship with the server.</summary>
public interface ITownNameStore {
    /// <summary>Reads every town that has a name of its own, by the name that ships with the server.</summary>
    Task<IReadOnlyDictionary<PlaceName, string>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Gives towns a name, or takes it back.</summary>
    /// <param name="names">New names by the name that ships with the server; null goes back to that one.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    Task SaveAsync(IReadOnlyDictionary<PlaceName, string?> names, CancellationToken cancellationToken);
}
