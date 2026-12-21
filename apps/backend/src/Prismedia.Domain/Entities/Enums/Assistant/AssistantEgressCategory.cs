namespace Prismedia.Domain.Entities;

/// <summary>
/// Category of data that may leave the server for a configured model provider. Administrators
/// enable each category per provider, and every run records what it sent.
/// </summary>
public enum AssistantEgressCategory {
    /// <summary>Titles, overviews, numbering and other catalog metadata.</summary>
    [Code("metadata")]
    Metadata,

    /// <summary>Short quoted excerpts from subtitles or transcripts.</summary>
    [Code("transcript-excerpts")]
    TranscriptExcerpts,

    /// <summary>Still frames from video files.</summary>
    [Code("frames")]
    Frames,

    /// <summary>Short audio clips.</summary>
    [Code("audio")]
    Audio,

    /// <summary>Downscaled poster and cover candidates from Identify plugins.</summary>
    [Code("artwork")]
    Artwork,

    /// <summary>Explicit chat attachments, separate from library media.</summary>
    [Code("attachments")]
    Attachments
}
