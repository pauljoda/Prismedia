using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;
using Prismedia.Application.Acquisition;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Media;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Processes;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Optional, server-controlled path to a local multilingual whisper.cpp model and CLI.</summary>
public sealed record EpisodeSpeechOptions(string? Model, string Executable, bool TranscribeScenes = false);

/// <summary>Checks the selected soundtrack, including relative timing against the original. Never sends audio to a provider.</summary>
internal sealed partial class EpisodeAudio(ProcessExecutor processes, MediaToolOptions tools, EpisodeSpeechOptions? speech) {
    private static readonly double[] TimingSamples = [.21, .47, .72];
    internal static readonly double[] BalanceSamples = [.. TimingSamples, .12, .32, .605, .84];
    // Keep 12-second samples disjoint and away from the credits.
    internal static bool CanMeasure(double duration) => double.IsFinite(duration) && duration >= 150;
    internal sealed record Clip(double[] Envelope, float[] Samples);
    private const int WindowBytes = 640; // 20 ms of signed mono PCM at 16 kHz
    private static string? Language(MediaStreamProbeResult stream) =>
        string.IsNullOrWhiteSpace(stream.Language) || stream.Language is SubtitleLanguages.Undetermined or MediaLanguageCodes.Multiple
            ? null : ReleaseLanguageDetection.Canonicalize(stream.Language);

    internal async Task CheckAsync(string original, string candidate, VideoProbeResult left, VideoProbeResult right,
        string folder, double duration, List<EpisodeMediaCheck> checks, bool checkDialogue, CancellationToken token, bool requireDialogueImprovement = false) {
        static MediaStreamProbeResult[] Sound(VideoProbeResult video) => (video.Streams ?? [])
            .Where(stream => stream.Type == StreamKind.Audio.ToCode()).OrderByDescending(stream => stream.IsDefault).ToArray();
        var owned = Sound(left);
        var incoming = Sound(right);
        if (owned.Length == 0 || incoming.Length == 0) {
            checks.Add(new("Audio", "Could not identify both soundtracks.", false));
            return;
        }
        var a = owned[0];
        var b = incoming[0];
        var lost = owned.Select(Language).OfType<string>().Except(incoming.Select(Language)).ToArray();
        var preserved = lost.Length == 0 && (Language(a) is null || Language(a) == Language(b))
            && b.Channels is > 0 && b.Channels >= a.Channels && b.SampleRate is > 0 && b.SampleRate >= Math.Min(44100, a.SampleRate ?? 0);
        checks.Add(new("Audio tracks", $"{Language(a) ?? "Untagged"} · {a.Channels} ch → {Language(b) ?? "Untagged"} · {b.Channels} ch"
            + (lost.Length > 0 ? ". Missing " + string.Join(", ", lost) : ""), preserved));
        if (!preserved) return;
        if (requireDialogueImprovement && (Language(a) is null || !checkDialogue || !CanMeasure(duration))) {
            checks.Add(new(DialogueBalance.ImprovementLabel, "Cannot verify the original language or sample enough dialogue.", false));
            return;
        }

        var matches = 0;
        var detections = new List<string>();
        var recognize = !string.IsNullOrWhiteSpace(speech?.Model);
        using var balance = checkDialogue && CanMeasure(duration) ? new DialogueBalance() : null;
        var samples = balance == null ? TimingSamples : BalanceSamples;
        for (var scene = 0; scene < samples.Length; scene++) {
            var start = duration * samples[scene];
            var path = Path.Combine(folder, "audio.wav");
            var first = await DecodeAsync(original, a.StreamIndex, start, path, token);
            var second = await DecodeAsync(candidate, b.StreamIndex, start, path, token);
            var (score, lag) = Align(first.Envelope, second.Envelope);
            var aligned = score >= .75 && Math.Abs(lag) <= 100;
            if (aligned) balance?.Add(scene, first.Samples, second.Samples, lag, requireDialogueImprovement);
            if (scene >= TimingSamples.Length) continue;
            if (aligned) matches++;
            checks.Add(new(EpisodeSceneCheck.SoundtrackLabel, score < .75 ? "No clear match" : $"{score:P0} envelope match · {lag:+0;-0;0} ms offset",
                score < .75 ? null : Math.Abs(lag) <= 100, start));
            if (recognize && second.Envelope.Length >= 150 && second.Envelope.Max() > 100) {
                var detected = await DetectAsync(path, token);
                if (detected is not null) detections.Add(detected);
            }
        }
        checks.Add(new("Audio timing", $"{matches} of 3 samples match within 100 ms", matches >= 2));
        if (balance != null) checks.Add(balance.Compare(requireDialogueImprovement));
        if (!recognize) {
            checks.Add(new("Spoken language", "No local spoken-language model configured.", null));
            return;
        }
        var agreed = detections.Count >= 2 && detections.Distinct().Count() == 1;
        var expected = Language(b);
        checks.Add(new("Spoken language", (agreed ? $"Heard {detections[0]} in {detections.Count} samples" : "Inconclusive or conflicting speech")
            + (expected is null ? " · no language tag" : $" · labeled {expected}"), agreed && detections[0] == expected));
    }

    internal async Task<Clip> DecodeAsync(string path, int index, double start, string destination, CancellationToken token) {
        var run = await processes.RunAsync(tools.FfmpegPath, ["-nostdin", "-v", "error", "-y", "-threads", "1",
            "-ss", start.ToString("F3", CultureInfo.InvariantCulture), "-i", path, "-map", $"0:{index}", "-t", "12",
            "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", "-map_metadata", "-1", "-f", "wav", destination],
            null, token, lowPriority: true);
        if (run.ExitCode != 0 || !File.Exists(destination) || new FileInfo(destination).Length > 400000) return new([], []);
        var bytes = await File.ReadAllBytesAsync(destination, token);
        var data = bytes.AsSpan().IndexOf("data"u8);
        if (data < 0 || data + 8 >= bytes.Length) return new([], []);
        data += 8;
        var envelope = new double[(bytes.Length - data) / WindowBytes];
        var samples = new float[envelope.Length * (WindowBytes / 2)];
        for (var i = 0; i < envelope.Length; i++) {
            long energy = 0;
            for (var offset = 0; offset < WindowBytes; offset += 2) {
                var value = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(data + i * WindowBytes + offset));
                samples[(i * WindowBytes + offset) / 2] = value / 32768f;
                energy += value * value;
            }
            envelope[i] = Math.Sqrt(energy / (WindowBytes / 2d));
        }
        return new(envelope, samples);
    }

    internal static (double Score, int Milliseconds) Align(double[] a, double[] b) {
        var length = Math.Min(a.Length, b.Length);
        if (length < 100 || a.Max() < 100 || b.Max() < 100) return (0, 0);
        double best = 0;
        int lag = 0;
        for (int shift = -25; shift <= 25; shift++) {
            double x = 0, y = 0, xy = 0, xx = 0, yy = 0;
            for (int i = 25; i < length - 25; i++) {
                var first = a[i];
                var second = b[i + shift];
                x += first; y += second; xy += first * second; xx += first * first; yy += second * second;
            }
            var n = length - 50;
            if (xx - x * x / n < n * 100 || yy - y * y / n < n * 100) continue;
            var score = (xy - x * y / n) / Math.Sqrt((xx - x * x / n) * (yy - y * y / n));
            if (score > best) (best, lag) = (score, shift * 20);
        }
        return (best, lag);
    }

    private async Task<string?> DetectAsync(string wav, CancellationToken token) {
        var run = await processes.RunAsync(speech!.Executable, ["-ng", "-dl", "-l", "auto", "-t", "2", "-m", speech.Model!, "-f", wav],
            null, token, new ProcessExecutionOptions(32768, 32768, InheritEnvironment: false), lowPriority: true);
        return run.ExitCode == 0 ? ParseDetection(run.StandardError + "\n" + run.StandardOutput) : null;
    }

    internal static string? ParseDetection(string log) {
        var match = Detection().Match(log);
        return match.Success && double.TryParse(match.Groups[2].Value, CultureInfo.InvariantCulture, out var probability)
            && probability is >= .8 and <= 1 ? ReleaseLanguageDetection.Canonicalize(match.Groups[1].Value) : null;
    }

    // prism-vocab: external whisper.cpp language detector output
    [GeneratedRegex(@"auto-detected language:\s*([a-z]{2,3})\s*\(p = ([0-9.]+)\)")]
    private static partial Regex Detection();
}
