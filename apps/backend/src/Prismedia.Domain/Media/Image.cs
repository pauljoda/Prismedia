using Prismedia.Domain.Capabilities;
using Prismedia.Domain.Entities;
using ContractCapability = Prismedia.Contracts.Entities.EntityCapability;
using MediaContentTypes = Prismedia.Contracts.Media.MediaContentTypes;
using PhotoMetadataDocumentCapability = Prismedia.Contracts.Entities.PhotoMetadataCapability;

namespace Prismedia.Domain.Media;

/// <summary>Defines the image kind and the camera metadata its document carries.</summary>
public sealed class ImageEntityKindDefinition() : EntityKindDefinition<Image>(
    EntityKind.Image,
    "image",
    "Image",
    "Images",
    EntityKindCategory.Media,
    EntityStorageShape.File,
    new EntityKindPresentation(
        EntityKindIcon.Image,
        EntityKindIcon.Image,
        1,
        1,
        EntityAccentHue.Blue,
        EntityAccentHue.Violet,
        EntityArtworkFit.Cover),
    new EntityKindNavigation(EntityKind.Image, "images", "/images", "/images/{id}"),
    new EntityKindSearch(9),
    behavior: new EntityKindBehavior(
        identification: new(AutoIdentifySelectorKind.Image),
        processing: new EntityProcessingPolicy(
            assetFamily: GeneratedAssetFamily.Image,
            probeJobType: JobType.ProbeImage,
            probeRequiresAutomaticMetadata: true,
            fingerprintJobType: JobType.FingerprintImage,
            previewJobType: JobType.GenerateImageThumbnail,
            previewRequiresAutomaticGeneration: true,
            generatedFileRoles: [EntityFileRole.Thumbnail, EntityFileRole.Preview]),
        engagement: new(
            EntityEngagementMode.None,
            defaultActivityKind: ConsumptionActivityKind.Viewing),
        libraryVisibility: EntityLibraryVisibilityPolicy.AncestorRoot,
        pictureEditing: EntityPictureEditing.OwnSource(EntityKind.Gallery),
        supportsFileDeletion: true),
    defaultCapabilities: static () => [new CapabilityConsumption()]),
    IIntegrationImportKindDefinition {
    /// <inheritdoc />
    public IntegrationImportPolicy IntegrationImport { get; } = new(
        LibraryRootMediaCapability.ScanImages,
        extensions: [".jpg", ".jpeg", ".png", ".webp"],
        mediaTypes: [MediaContentTypes.ImageJpeg, MediaContentTypes.ImagePng, MediaContentTypes.ImageWebp],
        maximumBytes: 64L * 1024 * 1024);

    /// <inheritdoc />
    public override EntityProgressTopology ProgressTopology => EntityProgressTopology.None;

    /// <inheritdoc />
    public override EntityStructurePolicy StructurePolicy { get; } = EntityStructurePolicy.RootOrChildOf(EntityKind.Gallery);

    /// <inheritdoc />
    public override bool OwnsMetadataRelationships => true;

    /// <inheritdoc />
    public override JobType? ImportScanJobType => JobType.ScanGallery;

    /// <inheritdoc />
    public override IReadOnlyList<Type> ProjectedCapabilityTypes => [typeof(PhotoMetadataDocumentCapability)];

    /// <inheritdoc />
    protected override IReadOnlyList<ContractCapability> ProjectCapabilities(
        Image entity,
        EntityKindProjectionContext context) {
        var photo = entity.Photo;
        return [new PhotoMetadataDocumentCapability(
            photo.Taken?.Local,
            photo.Taken?.UtcOffsetMinutes,
            photo.Taken?.Source,
            photo.CameraMake,
            photo.CameraModel,
            photo.LensModel,
            photo.Aperture,
            photo.ExposureSeconds,
            photo.Iso,
            photo.FocalLengthMm,
            photo.FocalLength35Mm,
            photo.Location?.Latitude,
            photo.Location?.Longitude,
            photo.Location?.AltitudeMeters)];
    }
}

/// <summary>
/// Domain model for a single image entity.
/// </summary>
public sealed class Image : Entity<ImageEntityKindDefinition> {
    public Image(
        Guid id,
        string title,
        IEnumerable<EntityCapability>? capabilities = null,
        PhotoMetadata? photo = null)
        : base(id, title, capabilities) {
        Photo = photo ?? PhotoMetadata.Empty;
    }

    /// <summary>What the camera recorded, or an empty record for an image not read yet.</summary>
    public PhotoMetadata Photo { get; }
}
