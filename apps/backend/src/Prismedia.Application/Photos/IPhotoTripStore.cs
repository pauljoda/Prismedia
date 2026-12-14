namespace Prismedia.Application.Photos;

/// <summary>Remembers what a person decided about trips. Trips are told apart by their days.</summary>
public interface IPhotoTripStore {
    /// <summary>Reads the days of every trip that should not be suggested as an album.</summary>
    Task<IReadOnlyList<(DateOnly FirstDay, DateOnly LastDay)>> ListDismissedAsync(CancellationToken cancellationToken);

    /// <summary>Dismisses the trip on the given days, or takes back every dismissal that overlaps them.</summary>
    Task SetDismissedAsync(DateOnly firstDay, DateOnly lastDay, bool dismissed, CancellationToken cancellationToken);

    /// <summary>Reads the names given to trips, with the days each was given for.</summary>
    Task<IReadOnlyList<(DateOnly FirstDay, DateOnly LastDay, string Name)>> ListNamesAsync(CancellationToken cancellationToken);

    /// <summary>Names the trip on the given days in place of every name that overlaps them, or takes those back.</summary>
    Task SetNameAsync(DateOnly firstDay, DateOnly lastDay, string? name, CancellationToken cancellationToken);
}
