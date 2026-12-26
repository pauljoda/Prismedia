using Microsoft.ML.OnnxRuntime;
using Prismedia.Contracts.Assistant;
using SileroVad;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>
/// Estimates dynamics between speech and non-speech passages. Both levels measure the full mix.
/// Use the original's speech mask on both aligned copies so a buried voice cannot relabel its own window.
/// </summary>
internal sealed class DialogueBalance : IDisposable {
    private const int Rate = 16000, Frame = 512, FramesPerBlock = 10, Block = Frame * FramesPerBlock;
    private const double LargeGap = 8, Regression = 4;
    private readonly List<Reading> speech = [], other = [];
    private Vad? detector;
    private bool unavailable;

    private readonly record struct Reading(int Scene, double Original, double Candidate) {
        internal double Change => Candidate - Original;
    }

    internal void Add(int scene, float[] original, float[]? candidate = null, int lagMs = 0) {
        if (unavailable || original.Length < Block) return;
        try {
            detector ??= new Vad(VadModelKind.V5, options => {
                options.IntraOpNumThreads = 1;
                options.InterOpNumThreads = 1;
            });
            Accumulate(scene, original, detector.GetSpeechProbabilities(original), candidate ?? original, lagMs);
        } catch (Exception error) when (error.GetBaseException() is DllNotFoundException or BadImageFormatException
            or EntryPointNotFoundException or OnnxRuntimeException) {
            // Unsupported native runtime. Preserve the independent timing and language checks.
            unavailable = true;
        }
    }

    internal void Accumulate(int scene, float[] original, float[] probabilities, float[] candidate, int lagMs) {
        // Average ten 32 ms decisions. Ignore ambiguous transitions, silence and incomplete blocks.
        for (int offset = 0; offset + Block <= original.Length; offset += Block) {
            int aligned = offset + lagMs * (Rate / 1000);
            if (aligned < 0 || aligned + Block > candidate.Length) continue;
            var probability = 0d;
            for (int i = 0; i < FramesPerBlock; i++) probability += probabilities[offset / Frame + i];
            probability /= FramesPerBlock;
            if (probability is not (>= .8 or <= .1)) continue;
            var level = Level(original.AsSpan(offset, Block));
            if (level < -55) continue;
            (probability >= .8 ? speech : other).Add(new(scene, level, Level(candidate.AsSpan(aligned, Block))));
        }
    }

    private static double Level(ReadOnlySpan<float> samples) {
        double energy = 0;
        foreach (var sample in samples) energy += sample * sample;
        return 10 * Math.Log10(Math.Max(energy / samples.Length, 1e-10));
    }

    private static double Percentile(IEnumerable<double> levels, double fraction) {
        var sorted = levels.Order().ToArray();
        var position = (sorted.Length - 1) * fraction;
        var lower = (int)position;
        return sorted[lower] + (position - lower) * (sorted[(int)Math.Ceiling(position)] - sorted[lower]);
    }

    // Require 6.4 s of speech and 4.8 s of other sound, each represented in at least two scenes.
    private static bool Supported(List<Reading> readings, int minimum) => readings.Count >= minimum
        && readings.GroupBy(item => item.Scene).Count(group => group.Count() >= 4) >= 2;
    private bool Enough => !unavailable && Supported(speech, 20) && Supported(other, 15);
    private double Gap(Func<Reading, double> value) =>
        Percentile(other.Select(value), .85) - Percentile(speech.Select(value), .5);

    internal string? Describe() {
        if (!Enough) return null;
        var gap = Gap(item => item.Original);
        return $"Dialogue gap {gap:+0.0;-0.0;0} dB (louder non-speech passages minus typical speech)"
            + (gap >= LargeGap ? ". Possible quiet dialogue." : ".");
    }

    internal EpisodeMediaCheck Compare() {
        const string label = "Dialogue balance";
        if (unavailable) return new(label, "The local voice detector is unavailable.", null);
        if (!Enough) return new(label, "Too few matched speech and non-speech passages to compare.", null);
        var before = Gap(item => item.Original);
        var after = Gap(item => item.Candidate);
        // A single new transient can change the upper percentile. Require a typical relative loss as well.
        var loss = Percentile(other.Select(item => item.Change), .5) - Percentile(speech.Select(item => item.Change), .5);
        var worse = after >= LargeGap && after - before >= Regression && loss >= Regression;
        return new(label, $"Louder non-speech passages relative to typical speech: {before:+0.0;-0.0;0} → {after:+0.0;-0.0;0} dB."
            + (worse ? " Dialogue may be harder to hear." : ""), worse ? false : after >= LargeGap ? null : true);
    }

    public void Dispose() => detector?.Dispose();
}
