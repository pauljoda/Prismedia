using System.Globalization;
using Prismedia.Application.Assistant;
using Prismedia.Application.Assistant.Moments;
using Prismedia.Application.Settings;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Processes;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Local comparison of a decoded candidate against the episode it would replace. Any failed check holds both copies.</summary>
public sealed partial class EpisodeSceneCheck(ProcessExecutor processes, MediaToolOptions tools, EpisodeSpeechOptions? speech = null, SettingsService? settings = null) {
    internal const string SceneLabel = "Scene", SoundtrackLabel = "Soundtrack";
    private static readonly double[] Fractions = [.17, .33, .51, .68, .83];

    /// <summary>Compares five aligned bursts and primary soundtracks under one time limit, retaining only measurements.</summary>
    public async Task<EpisodeMediaReview> ReviewAsync(string original, string candidate, double duration, CancellationToken token,
        bool checkAddedSubtitles = false, bool requireDialogueImprovement = false) {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var checks = new List<EpisodeMediaCheck>();
        var folder = Directory.CreateTempSubdirectory();
        try {
            var probe = new MediaProbeService(processes, tools);
            var a = await probe.ProbeVideoAsync(original, timeout.Token);
            var b = await probe.ProbeVideoAsync(candidate, timeout.Token);
            if (!Usable(a) || !Usable(b) || !double.IsFinite(duration) || duration < 5)
                return Hold("Cannot establish the video dimensions, duration or main stream.");
            var before = Aspect(a!);
            var after = Aspect(b!);
            checks.Add(new("Display", $"{a!.Width} × {a.Height} ({before:F2}) → {b!.Width} × {b.Height} ({after:F2})",
                Math.Abs(before / after - 1) <= .025));
            checks.Add(new("Cadence", $"{a.FrameRate:0.##} → {b.FrameRate:0.##} fps · {b.FieldOrder ?? "unknown field order"}",
                !Interlaced(b) && a.FrameRate > 0 && b.FrameRate >= .95 * a.FrameRate));
            if (checks.Any(check => check.Passed == false)) return Result();
            var unchanged = checkAddedSubtitles && a.Width == b.Width && a.Height == b.Height
                && a.SubtitleStreams is { Count: 0 } && b.SubtitleStreams is { Count: > 0 };
            var details = 0;
            var preserved = 0;
            var framing = 0;
            var motion = 0;
            var artifacts = 0;
            foreach (var fraction in Fractions) {
                var seconds = duration * fraction;
                var first = await BurstAsync(original, seconds, folder.FullName, b.Width!.Value, b.Height!.Value, timeout.Token);
                var second = await BurstAsync(candidate, seconds, folder.FullName, b.Width.Value, b.Height.Value, timeout.Token);
                if (first is null || second is null) return Hold("Could not decode a complete comparison sample.");
                var sample = EpisodePicture.Compare(first.Motion, second.Motion, first.Picture, second.Picture, b.Width.Value, b.Height.Value);
                unchanged = unchanged && first.Picture.AsSpan().SequenceEqual(second.Picture)
                    && first.Motion.AsSpan().SequenceEqual(second.Motion);
                if (sample.DetailGain >= .12) details++;
                if (sample.DetailGain >= -.05) preserved++;
                if (sample.FramingChanged) framing++;
                if (sample.MotionChanged) motion++;
                if (sample.Artifacts) artifacts++;
                checks.Add(new(SceneLabel, $"{sample.Agreement:P0} match · {sample.DetailGain:+0%;-0%;0%} edge detail"
                    + (sample.FramingChanged ? " · borders changed" : "") + (sample.MotionChanged ? " · motion changed" : "")
                    + (sample.Artifacts ? " · block or comb pattern" : ""), sample.Agreement >= .85, seconds));
            }
            checks.Add(new("Framing", $"{framing} of 5 scenes changed borders", framing < 2));
            checks.Add(new("Motion", $"{motion} of 5 scenes show repeated or irregular frames", motion < 2));
            checks.Add(new("Artifacts", $"{artifacts} of 5 scenes show stronger block or comb patterns", artifacts < 2));
            if (requireDialogueImprovement) {
                // Equivalent pictures are sufficient only with a separate, positive dialogue verdict.
                // Higher-resolution candidates must still prove they are not upscales.
                if (b.Width > a.Width || b.Height > a.Height)
                    checks.Add(new("Resolution", $"{details} of 5 scenes gained at least 12% edge detail", details >= 3));
                checks.Add(new("Detail", $"{preserved} of 5 scenes retained at least 95% edge detail",
                    preserved == Fractions.Length && b.Width >= a.Width && b.Height >= a.Height));
            } else if (unchanged && !checks.Any(check => check.Passed == false)) {
                // Same decoded picture, measured usability gain. A track label or empty stream is insufficient.
                var count = await CountCuesAsync(candidate, b.SubtitleStreams!, folder.FullName, duration, timeout.Token);
                checks.Add(new("Detail", "All five picture and motion samples match the original.", true));
                checks.Add(new("Subtitles", $"{count} distinct timed lines in a new text track", count >= 3));
            } else {
                checks.Add(new("Detail", $"{details} of 5 scenes gained at least 12% edge detail over a resized original"
                    + (details < 3 ? ". Possible upscale or softer master." : "."), details >= 3));
            }
            if (!checks.Any(check => check.Passed == false)) {
                var signals = settings == null ? null : await UpgradeSignals.ReadAsync(settings, timeout.Token);
                if (requireDialogueImprovement && signals?.CanTryDialogue != true)
                    return Hold("Dialogue trials are disabled. Both copies were preserved.");
                await new EpisodeAudio(processes, tools, speech).CheckAsync(original, candidate, a, b, folder.FullName,
                    duration, checks, signals?.DialogueBalance != false, timeout.Token, requireDialogueImprovement);
            }
            return Result();
        } catch (OperationCanceledException) when (!token.IsCancellationRequested) {
            return Hold("Local quality checks exceeded five minutes.");
        } catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) {
            return Hold("Local media tools could not complete the comparison. Check the worker configuration.");
        } finally {
            folder.Delete(true);
        }

        EpisodeMediaReview Hold(string reason) => new(false, reason, checks);
        EpisodeMediaReview Result() => checks.FirstOrDefault(check => check.Passed == false) is { } issue
            ? Hold($"Held for review. {issue.Label} · {issue.Detail}") : new(true, "Local quality checks passed.", checks);
    }

    private async Task<int> CountCuesAsync(string path, IReadOnlyList<SubtitleStreamInfo> tracks, string folder,
        double duration, CancellationToken token) {
        var files = await new ThumbnailService(processes, toolOptions: tools)
            .ExtractSubtitlesAsync(path, folder, tracks.Take(3).ToArray(), token);
        var best = 0;
        foreach (var file in files) {
            if (new FileInfo(file).Length > 2_000_000) continue;
            var cues = WebVttCueParser.Parse(await File.ReadAllTextAsync(file, token));
            var usable = cues.Where(cue => cue.EndSeconds > cue.StartSeconds && cue.EndSeconds <= duration
                && cue.Text.Any(char.IsLetterOrDigit)).ToArray();
            if (usable.Length < 3 || usable.Max(cue => cue.EndSeconds) - usable.Min(cue => cue.StartSeconds) < duration * .5) continue;
            best = Math.Max(best, usable.Select(cue => cue.Text).Distinct().Count());
        }
        return best;
    }

    private static bool Usable(VideoProbeResult? video) => video is { Width: >= 96 and <= 4096, Height: >= 54 and <= 2160 }
        && video.Streams?.Count(stream => stream.Type == StreamKind.Video.ToCode()) == 1;

    private static double Aspect(VideoProbeResult video) =>
        video.DisplayAspect?.Split(':') is [var w, var h] && int.TryParse(w, out var x) && int.TryParse(h, out var y) && x > 0 && y > 0
            ? (double)x / y : (double)video.Width!.Value / video.Height!.Value;

    // prism-vocab: external ffprobe field_order
    private static bool Interlaced(VideoProbeResult video) => video.FieldOrder is "tt" or "bb" or "tb" or "bt";

    private sealed record Burst(byte[] Motion, byte[] Picture);

    private async Task<Burst?> BurstAsync(string source, double seconds, string folder, int width, int height, CancellationToken token) {
        var motion = Path.Combine(folder, "motion");
        var picture = Path.Combine(folder, "picture");
        var result = await processes.RunAsync(tools.FfmpegPath, ["-nostdin", "-v", "error", "-y", "-threads", "1",
            "-ss", seconds.ToString("F3", CultureInfo.InvariantCulture), "-i", source, "-filter_threads", "1",
            "-map", "0:V:0", "-frames:v", "1", "-vf", $"scale={width}:{height}:flags=bicubic,format=gray",
            "-threads", "1", "-f", "rawvideo", picture,
            "-map", "0:V:0", "-frames:v", EpisodePicture.Count.ToString(CultureInfo.InvariantCulture),
            "-vf", $"fps=8,scale={EpisodePicture.Width}:{EpisodePicture.Height}:flags=area,format=gray",
            "-threads", "1", "-f", "rawvideo", motion], null, token, lowPriority: true);
        if (result.ExitCode != 0 || new FileInfo(motion).Length != EpisodePicture.Frame * EpisodePicture.Count
            || new FileInfo(picture).Length != width * height) return null;
        return new(await File.ReadAllBytesAsync(motion, token), await File.ReadAllBytesAsync(picture, token));
    }
}
