using Prismedia.Domain.Capabilities;
using Prismedia.Domain.Entities;
using ThumbnailMetaIcons = Prismedia.Contracts.Entities.EntityThumbnailMetaIcons;

namespace Prismedia.Domain.Media;

/// <summary>Defines the book-author grouping kind and its shared-root behavior.</summary>
public sealed class BookAuthorEntityKindDefinition() : RootEntityKindDefinition<BookAuthor>(
    EntityKind.BookAuthor,
    "book-author",
    "Book Author",
    "Authors",
    EntityKindCategory.Media,
    EntityStorageShape.Folder,
    new EntityKindPresentation(
        EntityKindIcon.Author,
        EntityKindIcon.Book,
        2,
        3,
        EntityPaper.Teal,
        EntityArtworkFit.Cover),
    new EntityKindNavigation(EntityKind.BookAuthor, "authors", "/authors", "/authors/{id}"),
    search: null,
    static root => new BookAuthor(root.Id, root.Title),
    behavior: new EntityKindBehavior(
        identification: new(enumeratesChildren: true),
        libraryVisibility: EntityLibraryVisibilityPolicy.FromDescendants(EntityKind.Book, 1),
        supportsFileDeletion: true),
    defaultCapabilities: static () => [new CapabilityCredits()]) {
    /// <inheritdoc />
    public override EntityProgressTopology ProgressTopology => EntityProgressTopology.None;

    /// <inheritdoc />
    public override EntityReviewPolicy Review => EntityReviewPolicy.Creator;

    /// <inheritdoc />
    public override EntityStructurePolicy StructurePolicy => EntityStructurePolicy.RootOnly;

    /// <inheritdoc />
    public override AcquisitionAncestorContextRole AcquisitionAncestorContextRole =>
        AcquisitionAncestorContextRole.Creator;

    /// <inheritdoc />
    public override IReadOnlyList<EntityStructuralCountDefinition> StructuralThumbnailCounts =>
        [new(EntityKind.Book, 1, ThumbnailMetaIcons.Book)];

    /// <inheritdoc />
    public override IReadOnlyList<RequestKindDescriptor> RequestKinds =>
    [
        new(RequestMediaKind.Author, "Author", "Authors", "book", EntityKind.Person, EntityKind.BookAuthor,
            ProfileEntityKind: EntityKind.Book,
            ReviewSelection: RequestReviewSelection.DirectChildren,
            IsContainer: true, ChildKind: RequestMediaKind.Book, Committable: true,
            AcquisitionKind: EntityKind.Book)
    ];
}

/// <summary>
/// Domain model for a book author: a folder-backed grouping that gathers an author's
/// books (<see cref="Book"/> children) under one heading, mirroring how a
/// <see cref="MusicArtist"/> groups albums. Carries its own metadata; the books
/// themselves are parented to the author.
/// </summary>
public sealed class BookAuthor : Entity<BookAuthorEntityKindDefinition> {
    /// <summary>
    /// Creates a book author grouping.
    /// </summary>
    /// <param name="id">Stable entity identity.</param>
    /// <param name="title">Display name of the author.</param>
    /// <param name="capabilities">Optional initial capability set.</param>
    public BookAuthor(Guid id, string title, IEnumerable<EntityCapability>? capabilities = null)
        : base(id, title, capabilities) {
    }

}
