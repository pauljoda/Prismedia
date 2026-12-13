namespace Prismedia.Contracts.Photos;

/// <summary>How a set of photos is tagged.</summary>
/// <param name="Tags">Tags found on the matching photos, the most used first.</param>
/// <param name="UntaggedCount">Number of matching photos without any tag.</param>
/// <param name="TotalCount">Number of matching photos.</param>
public sealed record PhotoTagsResponse(IReadOnlyList<PhotoTag> Tags, int UntaggedCount, int TotalCount);

/// <summary>A tag and how many of the matching photos have it.</summary>
/// <param name="Id">Identifier of the tag.</param>
/// <param name="Name">Name of the tag.</param>
/// <param name="Count">Number of matching photos with the tag.</param>
public sealed record PhotoTag(Guid Id, string Name, int Count);

/// <summary>Asks how individual photos are tagged.</summary>
/// <param name="PhotoIds">Photos to look at.</param>
public sealed record PhotoTagsSelectionRequest(IReadOnlyList<Guid> PhotoIds);

/// <summary>Changes the tags of several photos. Tags that are in neither list stay as they are.</summary>
/// <param name="PhotoIds">Photos to change.</param>
/// <param name="Add">Names of tags every photo should have. A tag that does not exist yet is created.</param>
/// <param name="Remove">Names of tags no photo should have.</param>
public sealed record PhotoTagsUpdateRequest(
    IReadOnlyList<Guid> PhotoIds,
    IReadOnlyList<string> Add,
    IReadOnlyList<string> Remove);

/// <summary>Result of changing the tags of several photos.</summary>
/// <param name="Updated">Number of photos whose tags changed.</param>
public sealed record PhotoTagsUpdateResponse(int Updated);
