using System.Globalization;
using Prismedia.Application.Assistant;
using Prismedia.Application.Assistant.Moments;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Media;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Processes;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Bounded local sampling. A chat tool can request speech only. Sending frames needs a separate administrator action.</summary>
internal sealed class AssistantScene(IAssistantCatalogReader catalog, VideoFrameSampler sampler, IAssistantModelResolver models,
    ICurrentUserContext user, EpisodeSpeechOptions speech, ProcessExecutor processes, MediaToolOptions tools) : IAssistantScene {
    private static readonly SemaphoreSlim SpeechSlot = new(1, 1);
    private int attempts;
    private static string Stamp(AssistantModelProfile profile, VideoFrameSampler.Source source) =>
        string.Concat(source.Stamp, ".", profile.ConfigurationRevision.UtcTicks.ToString(CultureInfo.InvariantCulture));
    private static AssistantSceneConsent Consent(AssistantModelProfile profile, VideoFrameSampler.Source source) =>
        new(profile.ProviderId, profile.ProviderName, profile.Model, Stamp(profile, source), profile.Kind == AssistantProviderKind.ChatGpt);

    private async Task<VideoFrameSampler.Source?> VisibleAsync(Guid id, bool showNsfw, CancellationToken token) {
        var adult = user.AllowNsfw && showNsfw;
        if (!user.IsAuthenticated || user.IsSystem || await catalog.GetAsync(id, !adult, token) == null) return null;
        return await sampler.SourceAsync(id, adult, token);
    }

    public async Task<AssistantSceneConsent?> PreviewAsync(Guid id, bool showNsfw, CancellationToken token) {
        if (!user.IsAdmin || await models.ResolveAsync(AssistantModelRole.Vision, token) is not { } vision ||
            !FrameIdentification.Allowed(vision.Profile) || await VisibleAsync(id, showNsfw, token) is not { } source) return null;
        return Consent(vision.Profile, source);
    }

    public async Task<MetadataFrame[]?> InspectAsync(Guid id, AssistantSceneRequest request, CancellationToken token) {
        if (!user.IsAdmin || request.Consent == null || await VisibleAsync(id, request.ShowNsfw, token) is not { } source ||
            await models.ResolveAsync(AssistantModelRole.Vision, token) is not { } preview ||
            !FrameIdentification.Allowed(preview.Profile) || Consent(preview.Profile, source) != request.Consent ||
            request.Seconds is { } at && (!double.IsFinite(at) || at < 0 || at >= source.Duration)) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(55));
        var samples = await sampler.SampleAsync(source, timeout.Token, ScenePoints(source.Duration, request.Seconds));
        if (samples.Length == 0 || await VisibleAsync(id, request.ShowNsfw, timeout.Token) != source ||
            await models.ResolveAsync(AssistantModelRole.Vision, timeout.Token) is not { } vision ||
            !FrameIdentification.Allowed(vision.Profile) || Consent(vision.Profile, source) != request.Consent) return null;
        var frames = await FrameIdentification.ReadAsync(vision, samples, timeout.Token, scene: true);
        return await VisibleAsync(id, request.ShowNsfw, timeout.Token) == source ? frames : null;
    }

    internal static int[] ScenePoints(double duration, double? seconds) =>
        (seconds is { } t ? new[] { t - 5, t, t + 5 } : new[] { duration * .2, duration * .5, duration * .8 })
            .Select(x => (int)Math.Clamp(x, 0, duration - .1)).Distinct().ToArray();

    public async Task<IReadOnlyList<SubtitleCue>> ListenAsync(Guid id, double centre, double radius, bool hideNsfw, CancellationToken token) {
        if (!speech.TranscribeScenes || !File.Exists(speech.Model) || !double.IsFinite(centre) || !double.IsFinite(radius)
            || centre < 0 || radius <= 0 || ++attempts > 2 || !await SpeechSlot.WaitAsync(0, token)) return [];
        try {
            if (await VisibleAsync(id, !hideNsfw, token) is not { } source || centre >= source.Duration) return [];
            var start = Math.Max(0, centre - Math.Min(radius, 30));
            var length = Math.Min(source.Duration, centre + Math.Min(radius, 30)) - start;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            var folder = Directory.CreateTempSubdirectory();
            try {
                var wav = Path.Combine(folder.FullName, "audio.wav");
                var output = Path.Combine(folder.FullName, "dialogue");
                var options = new ProcessExecutionOptions(4096, 4096, InheritEnvironment: false);
                var audio = await processes.RunAsync(tools.FfmpegPath, ["-nostdin", "-v", "error", "-threads", "1",
                    "-protocol_whitelist", "file", "-format_whitelist", MediaContainers.LocalDemuxers,
                    "-ss", start.ToString("F3", CultureInfo.InvariantCulture), "-i", source.Path, "-map", "0:a:0",
                    "-t", length.ToString("F3", CultureInfo.InvariantCulture), "-ac", "1", "-ar", "16000",
                    "-c:a", "pcm_s16le", "-map_metadata", "-1", "-f", "wav", wav], null, timeout.Token, options, lowPriority: true);
                if (audio.ExitCode != 0 || !File.Exists(wav) || new FileInfo(wav).Length is < 3200 or > 2000000) return [];
                var run = await processes.RunAsync(speech.Executable, ["-ng", "-l", "auto", "-t", "2", "-m", speech.Model,
                    "-f", wav, "-ovtt", "-of", output], null, timeout.Token, options, lowPriority: true);
                var file = new FileInfo(output + ".vtt");
                if (run.ExitCode != 0 || !file.Exists || file.Length > 64000 || await VisibleAsync(id, !hideNsfw, token) != source) return [];
                return Offset(await File.ReadAllTextAsync(file.FullName, timeout.Token), start, length);
            } finally { folder.Delete(true); }
        } catch (Exception) when (!token.IsCancellationRequested) { return []; }
        finally { SpeechSlot.Release(); }
    }

    internal static SubtitleCue[] Offset(string transcript, double start, double length) =>
        WebVttCueParser.Parse(transcript).Where(c => c.StartSeconds >= 0 && c.StartSeconds < length && c.EndSeconds > c.StartSeconds)
            .Take(40).Select(c => c with { StartSeconds = start + c.StartSeconds, EndSeconds = start + Math.Min(length, c.EndSeconds) }).ToArray();
}
