using System.Globalization;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Processes;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Local, conservative identity check. Matching scene structure is not a claim about perceptual quality.</summary>
public sealed class EpisodeSceneCheck(ProcessExecutor processes, MediaToolOptions tools) {
    private static readonly double[] Fractions = [0.17, 0.33, 0.51, 0.68, 0.83];

    /// <summary>Checks five aligned scenes away from the credits. A missing or featureless sample cannot establish identity.</summary>
    public async Task<bool> MatchesAsync(string original, string candidate, double duration, CancellationToken token) {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var folder = Directory.CreateTempSubdirectory();
        try {
            foreach (var fraction in Fractions) {
                var seconds = (duration * fraction).ToString("F3", CultureInfo.InvariantCulture);
                var left = await FrameAsync(original, seconds, Path.Combine(folder.FullName, "original"), timeout.Token);
                var right = await FrameAsync(candidate, seconds, Path.Combine(folder.FullName, "candidate"), timeout.Token);
                if (left is null || right is null || !Correlates(left, right)) return false;
            }
            return true;
        } catch (OperationCanceledException) when (!token.IsCancellationRequested) {
            return false;
        } finally {
            folder.Delete(true);
        }
    }

    private async Task<byte[]?> FrameAsync(string source, string seconds, string output, CancellationToken token) {
        var process = await processes.RunAsync(tools.FfmpegPath, ["-nostdin", "-v", "error", "-y", "-threads", "1",
            "-ss", seconds, "-i", source, "-map", "0:V:0", "-frames:v", "1", "-filter_threads", "1",
            "-vf", "scale=96:54:flags=area,format=gray", "-threads", "1", "-f", "rawvideo", output], null, token, lowPriority: true);
        return process.ExitCode == 0 && File.Exists(output) && new FileInfo(output).Length == 96 * 54
            ? await File.ReadAllBytesAsync(output, token) : null;
    }

    private static bool Correlates(byte[] left, byte[] right) {
        var a = left.Average(value => (double)value);
        var b = right.Average(value => (double)value);
        double xy = 0, xx = 0, yy = 0;
        for (var i = 0; i < left.Length; i++) {
            var x = left[i] - a;
            var y = right[i] - b;
            xy += x * y;
            xx += x * x;
            yy += y * y;
        }
        return Math.Min(xx, yy) > left.Length * 64 && xy >= 0.85 * Math.Sqrt(xx * yy);
    }
}
