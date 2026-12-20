using System.Globalization;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Processes;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Local comparison of a decoded candidate against the episode it would replace. Any failed check holds both copies.</summary>
public sealed partial class EpisodeSceneCheck(ProcessExecutor processes, MediaToolOptions tools, EpisodeSpeechOptions? speech = null) {
    internal const string SceneLabel = "Scene", SoundtrackLabel = "Soundtrack";
    private static readonly double[] Fractions = [.17, .33, .51, .68, .83];

    /// <summary>Compares five aligned bursts and primary soundtracks under one time limit, retaining only measurements.</summary>
    public async Task<EpisodeMediaReview> ReviewAsync(string original, string candidate, double duration, CancellationToken token) {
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
            var details = 0;
            var framing = 0;
            var motion = 0;
            var artifacts = 0;
            foreach (var fraction in Fractions) {
                var seconds = duration * fraction;
                var first = await BurstAsync(original, seconds, folder.FullName, b.Width!.Value, b.Height!.Value, timeout.Token);
                var second = await BurstAsync(candidate, seconds, folder.FullName, b.Width.Value, b.Height.Value, timeout.Token);
                if (first is null || second is null) return Hold("Could not decode a complete comparison sample.");
                var sample = EpisodePicture.Compare(first.Motion, second.Motion, first.Picture, second.Picture, b.Width.Value, b.Height.Value);
                if (sample.DetailGain >= .12) details++;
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
            checks.Add(new("Detail", $"{details} of 5 scenes gained at least 12% edge detail over a resized original"
                + (details < 3 ? ". Possible upscale or softer master." : "."), details >= 3));
            if (!checks.Any(check => check.Passed == false))
                await new EpisodeAudio(processes, tools, speech).CheckAsync(original, candidate, a, b, folder.FullName, duration, checks, timeout.Token);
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
