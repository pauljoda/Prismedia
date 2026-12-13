using Prismedia.Domain.Media;

namespace Prismedia.Application.Jobs.Ports;

/// <summary>Measures what a photo looks like.</summary>
public interface IPhotoAnalyzer {
    /// <summary>Measures a photo from its thumbnail, or returns null when the thumbnail cannot be read.</summary>
    /// <param name="thumbnailPath">Absolute path of the photo's thumbnail.</param>
    PhotoAnalysis? Analyze(string thumbnailPath);
}

/// <summary>Stores what was measured from photos and tracks which photos still need measuring.</summary>
public interface IPhotoAnalysisPersistence {
    /// <summary>Replaces the stored measurements of a photo.</summary>
    /// <param name="imageId">Measured image.</param>
    /// <param name="analysis">Measurements, or null when the picture could not be read.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task SavePhotoAnalysisAsync(Guid imageId, PhotoAnalysis? analysis, CancellationToken cancellationToken);

    /// <summary>Counts photos with a thumbnail that the current analyzer has not measured.</summary>
    Task<int> CountUnmeasuredPhotosAsync(CancellationToken cancellationToken);

    /// <summary>Lists unmeasured photos in identifier order.</summary>
    /// <param name="afterId">Last identifier of the previous page, or null for the first page.</param>
    /// <param name="limit">Largest number of photos to return.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task<IReadOnlyList<Guid>> ListUnmeasuredPhotosAsync(Guid? afterId, int limit, CancellationToken cancellationToken);
}
