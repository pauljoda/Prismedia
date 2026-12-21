using Prismedia.Application.Assistant.Moments;
using Prismedia.Contracts.Assistant;

namespace Prismedia.Application.Assistant;

/// <summary>On-demand checks of a visible, unambiguous video. No media assets are retained.</summary>
public interface IAssistantScene {
    /// <summary>Identify a permitted source and destination without sampling or calling a provider.</summary>
    Task<AssistantSceneConsent?> PreviewAsync(Guid id, bool showNsfw, CancellationToken token);
    /// <summary>Revalidate consent on the exact source and connection before sending up to three images.</summary>
    Task<MetadataFrame[]?> InspectAsync(Guid id, AssistantSceneRequest request, CancellationToken token);
    /// <summary>Optional local speech recognition for a short stretch with no indexed subtitles.</summary>
    Task<IReadOnlyList<SubtitleCue>> ListenAsync(Guid id, double centre, double radius, bool hideNsfw, CancellationToken token);
}
