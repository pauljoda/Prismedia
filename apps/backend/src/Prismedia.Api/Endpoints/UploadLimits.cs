namespace Prismedia.Api.Endpoints;

/// <summary>Size limits shared by endpoints that accept media files as multipart form data.</summary>
internal static class UploadLimits {
    /// <summary>
    /// Largest multipart media upload, applied to both the request body and its form parts. The framework
    /// defaults (30 MB and 128 MB) reject ordinary video files.
    /// </summary>
    internal const long MultipartMediaBytes = 250L * 1024 * 1024 * 1024;
}
