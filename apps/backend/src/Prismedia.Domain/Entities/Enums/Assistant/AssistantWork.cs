namespace Prismedia.Domain.Entities;

/// <summary>What initiated a metered call, independent of the model role or provider.</summary>
public enum AssistantWork {
    [Code("conversation")] Conversation,
    [Code("content-finding")] ContentFinding,
    [Code("metadata-cleanup")] MetadataCleanup,
    [Code("series-upgrade")] SeriesUpgrade,
    [Code("artwork-review")] ArtworkReview,
    [Code("frame-identification")] FrameIdentification,
    [Code("scene-check")] SceneCheck
}
