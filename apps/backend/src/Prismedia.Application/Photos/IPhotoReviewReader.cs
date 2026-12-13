using Prismedia.Contracts.Photos;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;

namespace Prismedia.Application.Photos;

/// <summary>Reads the photos that may need a decision.</summary>
public interface IPhotoReviewReader {
    /// <summary>Counts what each review list holds.</summary>
    Task<PhotoReviewListsResponse> CountReviewListsAsync(PhotoQuery query, CancellationToken cancellationToken);

    /// <summary>Reads the groups of a list that compares photos.</summary>
    /// <param name="query">Photos to compare.</param>
    /// <param name="list">Either <see cref="PhotoReviewList.Similar"/> or <see cref="PhotoReviewList.Duplicates"/>.</param>
    /// <param name="limit">Most groups to return.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<PhotoGroupsResponse> ListPhotoGroupsAsync(
        PhotoQuery query,
        PhotoReviewList list,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>Reads which photos nobody has organized yet.</summary>
    Task<IReadOnlyList<Guid>> ListNewPhotoIdsAsync(PhotoQuery query, CancellationToken cancellationToken);
}

/// <summary>Stores decisions made while reviewing photos.</summary>
public interface IPhotoReviewStore {
    /// <summary>
    /// Records that someone looked at photos and kept them, which makes them organized and settles suggestions
    /// about them, or takes back only that record.
    /// </summary>
    /// <param name="photoIds">Photos to change.</param>
    /// <param name="kept">Whether the photos were kept.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>Number of photos found.</returns>
    Task<int> SetKeptAsync(IReadOnlyCollection<Guid> photoIds, bool kept, CancellationToken cancellationToken);

    /// <summary>Records that someone compared photos with each other, or takes that back.</summary>
    /// <param name="photoIds">Photos to change.</param>
    /// <param name="compared">Whether the photos were compared.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>Number of photos found.</returns>
    Task<int> SetComparedAsync(IReadOnlyCollection<Guid> photoIds, bool compared, CancellationToken cancellationToken);

    /// <summary>
    /// Marks photos as organized without anyone having looked at them, so suggestions about them stay.
    /// </summary>
    /// <param name="photoIds">Photos to change.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>Number of photos that changed.</returns>
    Task<int> OrganizeAsync(IReadOnlyCollection<Guid> photoIds, CancellationToken cancellationToken);

    /// <summary>Sets when photos were taken. The date stays when their files are read again.</summary>
    /// <param name="photoIds">Photos to change.</param>
    /// <param name="takenAt">Local time where the photos were taken; null takes back dates that someone entered, and has those files read again.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>Number of photos that changed.</returns>
    Task<int> SetTakenAtAsync(IReadOnlyCollection<Guid> photoIds, DateTime? takenAt, CancellationToken cancellationToken);

    /// <summary>Moves the dates of photos by the same amount. Photos without a date are left alone.</summary>
    /// <param name="photoIds">Photos to change.</param>
    /// <param name="firstTakenAt">
    /// Date of the earliest of these photos as the caller knows it. Nothing changes when it is another one by
    /// now, so sending the same shift twice never moves photos twice.
    /// </param>
    /// <param name="shift">How far to move the dates.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>Number of photos that changed, or null when the dates are no longer what the caller knows.</returns>
    Task<int?> ShiftTakenAtAsync(
        IReadOnlyCollection<Guid> photoIds,
        DateTime firstTakenAt,
        TimeSpan shift,
        CancellationToken cancellationToken);

    /// <summary>Sets where photos were taken. The place stays when their files are read again.</summary>
    /// <param name="photoIds">Photos to change.</param>
    /// <param name="location">Where the photos were taken; null takes back places that someone entered, and has those files read again.</param>
    /// <param name="onlyMissing">Whether photos that already have a place keep it.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>Number of photos that changed.</returns>
    Task<int> SetLocationAsync(
        IReadOnlyCollection<Guid> photoIds,
        PhotoLocation? location,
        bool onlyMissing,
        CancellationToken cancellationToken);
}
