using Prismedia.Domain.Capabilities;
using Prismedia.Domain.Entities;
using ContractCapability = Prismedia.Contracts.Entities.EntityCapability;
using CoverSelectionDocumentCapability = Prismedia.Contracts.Entities.CoverSelectionCapability;
using GalleryMetadataDocumentCapability = Prismedia.Contracts.Entities.GalleryMetadataCapability;
using ThumbnailMetaIcons = Prismedia.Contracts.Entities.EntityThumbnailMetaIcons;
using MediaContentTypes = Prismedia.Contracts.Media.MediaContentTypes;

namespace Prismedia.Domain.Media;

/// <summary>Defines the gallery kind and its default credits capability.</summary>
public sealed class GalleryEntityKindDefinition() : EntityKindDefinition<Gallery>(
    EntityKind.Gallery,
    "gallery",
    "Gallery",
    "Galleries",
    EntityKindCategory.Media,
    EntityStorageShape.Folder,
    new EntityKindPresentation(
        EntityKindIcon.Gallery,
        EntityKindIcon.Gallery,
        1,
        1,
        EntityPaper.Moss,
        EntityArtworkFit.Cover,
        usesRepresentativeChildArtwork: true),
    new EntityKindNavigation(EntityKind.Gallery, "galleries", "/galleries", "/galleries/{id}"),
    new EntityKindSearch(6),
    new EntityKindBehavior(
        identification: new(AutoIdentifySelectorKind.Gallery),
        engagement: new(
            EntityEngagementMode.None,
            defaultActivityKind: ConsumptionActivityKind.Viewing),
        catalogVisibility: new(topLevelOnlySurfaces: EntityCatalogSurface.KindBrowse),
        libraryVisibility: EntityLibraryVisibilityPolicy.DirectRoot,
        pictureEditing: EntityPictureEditing.Container(EntityKind.Image),
        supportsFileDeletion: true),
    defaultCapabilities: static () => [new CapabilityCredits(), new CapabilityConsumption()]),
    IIntegrationImportKindDefinition {
    /// <inheritdoc />
    /// <remarks>A gallery arrives as an ordered set of still images in its own folder.</remarks>
    public IntegrationImportPolicy IntegrationImport { get; } = new(
        LibraryRootMediaCapability.ScanImages,
        extensions: [],
        mediaTypes: [],
        requiresRecursiveRoot: true,
        contentKind: EntityKind.Image);

    /// <inheritdoc />
    public override EntityProgressTopology ProgressTopology => EntityProgressTopology.None;

    /// <inheritdoc />
    public override EntityReviewPolicy Review => EntityReviewPolicy.Work;

    /// <inheritdoc />
    public override EntityStructurePolicy StructurePolicy { get; } = EntityStructurePolicy.RootOrChildOf(EntityKind.Gallery);

    /// <inheritdoc />
    public override bool OwnsMetadataRelationships => true;

    /// <inheritdoc />
    public override JobType? ImportScanJobType => JobType.ScanGallery;

    /// <inheritdoc />
    public override IReadOnlyList<EntityStructuralCountDefinition> StructuralThumbnailCounts =>
        [new(EntityKind.Image, 1, ThumbnailMetaIcons.Image)];

    /// <inheritdoc />
    public override IReadOnlyList<Type> ProjectedCapabilityTypes =>
        [typeof(GalleryMetadataDocumentCapability), typeof(CoverSelectionDocumentCapability)];

    /// <inheritdoc />
    protected override IReadOnlyList<ContractCapability> ProjectCapabilities(
        Gallery entity,
        EntityKindProjectionContext context) =>
        [
            new GalleryMetadataDocumentCapability(entity.GalleryType),
            new CoverSelectionDocumentCapability(entity.CoverImageId)
        ];
}

/// <summary>
/// Domain model for an image gallery.
/// </summary>
public sealed class Gallery : Entity<GalleryEntityKindDefinition> {
    public Gallery(
        Guid id,
        string title,
        GalleryType galleryType,
        Guid? coverImageId,
        IEnumerable<EntityCapability>? capabilities = null,
        bool preserveContainer = false)
        : base(id, title, capabilities) {
        GalleryType = galleryType;
        CoverImageId = coverImageId;
        PreserveContainer = preserveContainer;
    }

    /// <summary>Whether explicitly selected grouping survives single-image folder collapse.</summary>
    public bool PreserveContainer { get; }
    public GalleryType GalleryType { get; private set; }
    public Guid? CoverImageId { get; private set; }
}
