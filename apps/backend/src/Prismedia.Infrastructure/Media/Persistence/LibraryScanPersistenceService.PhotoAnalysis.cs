using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Media.Persistence;

public sealed partial class LibraryScanPersistenceService : IPhotoAnalysisPersistence {
    /// <inheritdoc />
    public async Task SavePhotoAnalysisAsync(Guid imageId, PhotoAnalysis? analysis, CancellationToken cancellationToken) {
        var row = await _db.PhotoAnalyses.FindAsync([imageId], cancellationToken);
        if (row is null) {
            row = new PhotoAnalysisRow { EntityId = imageId };
            _db.PhotoAnalyses.Add(row);
        }

        row.Signature = analysis?.Signature.ToBytes();
        row.Sharpness = analysis?.Sharpness;
        row.AnalyzerVersion = PhotoAnalysis.AnalyzerVersion;
        row.AnalyzedAt = DateTimeOffset.UtcNow;
        await SaveChangesWithLifecycleAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> CountUnmeasuredPhotosAsync(CancellationToken cancellationToken) =>
        UnmeasuredPhotos().CountAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> ListUnmeasuredPhotosAsync(Guid? afterId, int limit, CancellationToken cancellationToken) {
        var unmeasured = UnmeasuredPhotos();
        if (afterId is { } last) unmeasured = unmeasured.Where(id => id > last);
        return await unmeasured.OrderBy(id => id).Take(limit).ToArrayAsync(cancellationToken);
    }

    private IQueryable<Guid> UnmeasuredPhotos() {
        var imageKind = EntityKind.Image.ToCode();
        return _db.Entities.AsNoTracking()
            .Where(entity => entity.KindCode == imageKind &&
                _db.EntityFiles.Any(file => file.EntityId == entity.Id && file.Role == EntityFileRole.Thumbnail) &&
                !_db.PhotoAnalyses.Any(analysis =>
                    analysis.EntityId == entity.Id && analysis.AnalyzerVersion >= PhotoAnalysis.AnalyzerVersion))
            .Select(entity => entity.Id);
    }
}
