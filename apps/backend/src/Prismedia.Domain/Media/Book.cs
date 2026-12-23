using Prismedia.Domain.Capabilities;
using Prismedia.Domain.Entities;
using BookMetadataDocumentCapability = Prismedia.Contracts.Entities.BookMetadataCapability;
using ContractCapability = Prismedia.Contracts.Entities.EntityCapability;
using ThumbnailMetaIcons = Prismedia.Contracts.Entities.EntityThumbnailMetaIcons;
using MediaContentTypes = Prismedia.Contracts.Media.MediaContentTypes;

namespace Prismedia.Domain.Media;

/// <summary>Defines the book kind, storage behavior, and default reading capabilities.</summary>
public sealed class BookEntityKindDefinition() : EntityKindDefinition<Book>(
    EntityKind.Book,
    "book",
    "Book",
    "Books",
    EntityKindCategory.Media,
    EntityStorageShape.Archive,
    new EntityKindPresentation(
        EntityKindIcon.Book,
        EntityKindIcon.Book,
        2,
        3,
        EntityPaper.Teal,
        EntityArtworkFit.Cover,
        usesRepresentativeChildArtwork: true),
    new EntityKindNavigation(EntityKind.Book, "books", "/books", "/books/{id}"),
    new EntityKindSearch(7),
    new EntityKindBehavior(
        identification: new(AutoIdentifySelectorKind.Book, enumeratesChildren: true),
        manualAcquisition: EntityManualAcquisitionPolicy.UploadAndReplacement,
        engagement: new(
            EntityEngagementMode.Reading,
            modalities: [ConsumptionModalityDefinition.Reading, ConsumptionModalityDefinition.Listening]),
        libraryVisibility: EntityLibraryVisibilityPolicy.DirectRoot,
        supportsFileDeletion: true,
        upgradeMode: EntityUpgradeMode.AtomicBookFile),
    defaultCapabilities: static () =>
    [
        new CapabilityStats(),
        new CapabilityProgress(),
        new CapabilityConsumption()
    ]),
    IAudioPlaybackOwnerKindDefinition,
    IManagedFulfillmentKindDefinition,
    IIntegrationImportKindDefinition {
    #region Variables

    /// <inheritdoc />
    public IntegrationImportPolicy IntegrationImport { get; } = new(
        LibraryRootMediaCapability.ScanBooks,
        extensions: [".epub", ".pdf"],
        mediaTypes: [MediaContentTypes.Epub, MediaContentTypes.Pdf]);

    /// <inheritdoc />
    public AudioPlaybackPolicy AudioPlaybackPolicy { get; } = new(
        EntityKind.AudioTrack,
        PreservesQueueOrder: true,
        SupportsPlaybackRate: true);

    /// <inheritdoc />
    /// <remarks>Ebook and audiobook are owned, monitored, and delivered independently under one work.</remarks>
    public ManagedFulfillmentPolicy ManagedFulfillment { get; } = new(
        identityFormats: [ProviderIdentityFormat.OpenLibraryWork],
        identityDescription: "one exact Open Library work",
        usesProfile: false,
        renditionTargets: new Dictionary<BookRendition, ManagedTarget> {
            [BookRendition.Ebook] = new(EntityKind.Book, ManagedTargetShape.Item),
            [BookRendition.Audiobook] = new(EntityKind.AudioTrack, ManagedTargetShape.Part)
        },
        requiredMonitoring: true,
        monitorsWholeItem: true);

    /// <inheritdoc />
    public override EntityProgressTopology ProgressTopology => EntityProgressTopology.Work(EntityKind.Book);

    /// <inheritdoc />
    public override EntityReviewPolicy Review => EntityReviewPolicy.FinishableWork;

    /// <inheritdoc />
    public override EntityStructurePolicy StructurePolicy { get; } =
        EntityStructurePolicy.RootOrChildOf(EntityKind.BookAuthor);

    /// <inheritdoc />
    public override bool OwnsMetadataRelationships => true;

    /// <inheritdoc />
    public override IReadOnlyList<EntityStructuralCountDefinition> StructuralThumbnailCounts =>
    [
        new(EntityKind.BookVolume, 1, ThumbnailMetaIcons.Volume),
        new(EntityKind.BookChapter, 2, ThumbnailMetaIcons.Chapter)
    ];

    /// <inheritdoc />
    public override IReadOnlyList<Type> ProjectedCapabilityTypes =>
        [typeof(BookMetadataDocumentCapability)];

    /// <inheritdoc />
    public override IReadOnlyList<RequestKindDescriptor> RequestKinds =>
    [
        new(RequestMediaKind.Book, "Book", "Books", "volume", EntityKind.Book, EntityKind.Book,
            ProfileEntityKind: EntityKind.Book,
            ReviewSelection: RequestReviewSelection.DirectChildrenWhenPresent,
            IsContainer: false, ChildKind: RequestMediaKind.Book, Committable: true,
            AcquisitionKind: EntityKind.Book, BookRendition: BookRendition.Ebook),
        new(RequestMediaKind.Audiobook, "Audiobook", "Audiobooks", null, EntityKind.Book, EntityKind.Book,
            ProfileEntityKind: EntityKind.Book,
            ReviewSelection: RequestReviewSelection.Root,
            IsContainer: false, ChildKind: null, Committable: true,
            AcquisitionKind: EntityKind.Book, BookRendition: BookRendition.Audiobook,
            IsDefaultEntityRequest: false)
    ];

    /// <inheritdoc />
    public override AcquisitionProfileDefinition AcquisitionProfile { get; } = new(
        "Books",
        0,
        LibraryRootMediaCapability.ScanBooks,
        [
            EntityDateType.Publication,
            EntityDateType.DigitalRelease,
            EntityDateType.PhysicalRelease,
            EntityDateType.Release
        ],
        "{Author}/{Title} ({Year})/{Title}{ - Volume}.{ext}",
        "{Author} {Title} {Year} {ext} — folder/file layout for the book payload",
        AcquisitionNamingFamily.Book,
        AcquisitionCheckpointProtocol.Placement,
        JobType.ScanBook);

    #endregion

    #region Actions - Projection

    /// <inheritdoc />
    protected override IReadOnlyList<ContractCapability> ProjectCapabilities(
        Book entity,
        EntityKindProjectionContext context) =>
        [new BookMetadataDocumentCapability(entity.BookType, entity.Format)];

    #endregion
}

/// <summary>
/// Domain model for a prose book published as one work. Chapters are navigation metadata within
/// that work; serialized comics use their separate series/volume/installment aggregate.
/// </summary>
public sealed class Book : Entity<BookEntityKindDefinition> {
    #region Variables

    /// <summary>Editorial type of the book, such as novel or nonfiction.</summary>
    public BookType BookType { get; private set; }

    /// <summary>
    /// Physical format of the book, which selects the reader and detail presentation.
    /// </summary>
    public BookFormat Format { get; private set; }

    #endregion

    #region Constructors

    /// <summary>Creates a Book with its editorial type and readable format.</summary>
    public Book(
        Guid id,
        string title,
        BookType bookType,
        BookFormat format = BookFormat.Epub,
        IEnumerable<EntityCapability>? capabilities = null,
        Guid? parentEntityId = null,
        int? sortOrder = null)
        : base(id, title, capabilities, parentEntityId: parentEntityId, sortOrder: sortOrder) {
        BookType = bookType;
        Format = format;
    }

    #endregion
}
