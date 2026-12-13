namespace Prismedia.Application.Photos;

/// <summary>Stores what people think of photos.</summary>
public interface IPhotoRatingStore {
    /// <summary>Gives photos the same rating from the current user. Photos they may not see are left out.</summary>
    /// <param name="photoIds">Photos to rate.</param>
    /// <param name="rating">Rating from 1 to 5, or null to take the ratings back.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>Number of photos found.</returns>
    Task<int> SetAsync(IReadOnlyCollection<Guid> photoIds, int? rating, CancellationToken cancellationToken);
}
