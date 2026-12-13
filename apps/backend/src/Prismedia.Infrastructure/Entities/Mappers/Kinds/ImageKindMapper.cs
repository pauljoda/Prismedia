using Microsoft.EntityFrameworkCore;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities.Mappers.Kinds;

internal sealed class ImageKindMapper(PrismediaDbContext db) : IEntityKindMapper {
    public EntityKind Kind => EntityKind.Image;

    public async Task<Entity> ConstructAsync(EntityRow row, CancellationToken cancellationToken) {
        var detail = await db.ImageDetails.AsNoTracking()
            .FirstOrDefaultAsync(d => d.EntityId == row.Id, cancellationToken);
        return new Image(row.Id, row.Title, photo: detail is null ? null : Photo(detail));
    }

    private static PhotoMetadata Photo(ImageDetailRow detail) => new() {
        Taken = detail is { TakenAtLocal: { } local, DateSource: { } source }
            ? new PhotoCaptureTime(local, detail.UtcOffsetMinutes, source)
            : null,
        Location = detail is { Latitude: { } latitude, Longitude: { } longitude }
            ? new PhotoLocation(latitude, longitude, detail.AltitudeMeters)
            : null,
        CameraMake = detail.CameraMake,
        CameraModel = detail.CameraModel,
        LensModel = detail.LensModel,
        Aperture = detail.Aperture,
        ExposureSeconds = detail.ExposureSeconds,
        Iso = detail.Iso,
        FocalLengthMm = detail.FocalLengthMm,
        FocalLength35Mm = detail.FocalLength35Mm
    };
}
