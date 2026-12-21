namespace Prismedia.Application.Videos;

/// <summary>Reads one local, visibility-checked still without creating a playback session.</summary>
public interface IPictureFrameReader {
    /// <summary>Return an SDR JPEG for the requested position, or null if unavailable or hidden.</summary>
    Task<byte[]?> ReadAsync(Guid entityId, double seconds, bool hideNsfw, CancellationToken token);
}
