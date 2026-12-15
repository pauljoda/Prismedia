using Prismedia.Contracts.Entities;

namespace Prismedia.Application.Entities;

/// <summary>Private storage scoped to the signed-in user, including when the user is an administrator.</summary>
public interface ISearchPinStore {
    /// <summary>Reads the owner's pins in creation order.</summary>
    Task<IReadOnlyList<SearchPin>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Persists a new named search for this owner and returns its assigned identity.</summary>
    Task<SearchPin> CreateAsync(string name, SearchPinCriteria criteria, CancellationToken cancellationToken);

    /// <summary>Renames an owned pin, returning null if it is missing or belongs to someone else.</summary>
    Task<SearchPin?> RenameAsync(Guid id, string name, CancellationToken cancellationToken);

    /// <summary>Removes only an owned pin and returns whether it existed.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);
}
