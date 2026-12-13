using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;

namespace Prismedia.Contracts.Photos;

/// <summary>Photos to leave out of a review, such as those already decided on but not yet deleted.</summary>
/// <param name="ExcludedPhotoIds">Photos to treat as if they were gone.</param>
public sealed record PhotoReviewRequest(IReadOnlyList<Guid> ExcludedPhotoIds);

/// <summary>The next photos, or groups of photos, of one review list.</summary>
/// <param name="List">The list.</param>
/// <param name="ExcludedPhotoIds">Photos to treat as if they were gone.</param>
/// <param name="Limit">Most photos or groups to return.</param>
public sealed record PhotoReviewListRequest(PhotoReviewList List, IReadOnlyList<Guid> ExcludedPhotoIds, int Limit);

/// <summary>How much each review list holds.</summary>
/// <param name="Lists">One entry for every list.</param>
public sealed record PhotoReviewListsResponse(IReadOnlyList<PhotoReviewListCount> Lists);

/// <summary>Size of one review list.</summary>
/// <param name="List">The list.</param>
/// <param name="Count">Number of photos, or of groups for lists that compare photos.</param>
public sealed record PhotoReviewListCount(PhotoReviewList List, int Count);

/// <summary>Photos that belong together in a list that compares photos.</summary>
/// <param name="Groups">The first groups, newest first.</param>
/// <param name="TotalCount">Number of groups in the list.</param>
public sealed record PhotoGroupsResponse(IReadOnlyList<PhotoGroup> Groups, int TotalCount);

/// <summary>Copies of one picture, or repeated shots of one scene.</summary>
/// <param name="Photos">The photos, with the one most worth keeping first.</param>
public sealed record PhotoGroup(IReadOnlyList<PhotoGroupMember> Photos);

/// <summary>One photo of a group with what helps to choose between them.</summary>
/// <param name="Photo">The photo.</param>
/// <param name="TakenAt">Local time where the photo was taken, when the camera or a person recorded it.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="SizeBytes">Size of the file.</param>
/// <param name="Folder">Library and folder that hold the file.</param>
/// <param name="Sharpness">Crispness from 0 to 100; null when there is too little detail to judge.</param>
/// <param name="HasPlace">Whether the photo records where it was taken.</param>
/// <param name="TagCount">Number of tags on the photo.</param>
public sealed record PhotoGroupMember(
    EntityThumbnail Photo,
    DateTime? TakenAt,
    int? Width,
    int? Height,
    long? SizeBytes,
    string? Folder,
    int? Sharpness,
    bool HasPlace,
    int TagCount);

/// <summary>Records that someone looked at photos and kept them, or takes that back.</summary>
/// <param name="PhotoIds">Photos to change.</param>
/// <param name="Kept">Whether the photos were kept. Keeping also makes them organized.</param>
public sealed record PhotosKeptRequest(IReadOnlyList<Guid> PhotoIds, bool Kept);

/// <summary>Records that someone compared photos with each other, or takes that back.</summary>
/// <param name="PhotoIds">Photos to change.</param>
/// <param name="Compared">Whether the photos were compared.</param>
public sealed record PhotosComparedRequest(IReadOnlyList<Guid> PhotoIds, bool Compared);

/// <summary>Sets when photos were taken. Their files are not changed.</summary>
/// <param name="PhotoIds">Photos to change.</param>
/// <param name="TakenAt">Local time where the photos were taken; null goes back to what their files say.</param>
public sealed record PhotoDateUpdateRequest(IReadOnlyList<Guid> PhotoIds, DateTime? TakenAt);

/// <summary>Result of changing several photos.</summary>
/// <param name="UpdatedCount">Number of photos that changed.</param>
public sealed record PhotosUpdatedResponse(int UpdatedCount);
