using Microsoft.ML.OnnxRuntime;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using SileroVad;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>
/// Estimates dynamics between speech and non-speech passages. Both levels measure the full mix.
/// Use the original's speech mask on both aligned copies so a buried voice cannot relabel its own window.
/// </summary>
internal sealed class DialogueBalance : IDisposable {
    private const int Rate = 16000, Frame = 512, FramesPerBlock = 10, Block = Frame * FramesPerBlock;
    private const double MeaningfulChange = 4;
    private readonly List<Reading> speech = [], other = [];
    private Vad? detector;
    private bool unavailable;
    private int confirmed;

    private readonly record struct Reading(int Scene, double Original, double Candidate) {
        internal double Change => Candidate - Original;
    }

    internal void Add(int scene, float[] original, float[]? candidate = null, int lagMs = 0, bool confirmSpeech = false) {
        if (unavailable || original.Length < Block) return;
        try {
            detector ??= new Vad(VadModelKind.V5, options => {
                options.IntraOpNumThreads = 1;
                options.InterOpNumThreads = 1;
            });
            var mask = detector.GetSpeechProbabilities(original);
            var confirmation = confirmSpeech && candidate != null ? detector.GetSpeechProbabilities(candidate) : null;
            Accumulate(scene, original, mask, candidate ?? original, lagMs, confirmation);
        } catch (Exception error) when (error.GetBaseException() is DllNotFoundException or BadImageFormatException
            or EntryPointNotFoundException or OnnxRuntimeException) {
            // Unsupported native runtime. Preserve the independent timing and language checks.
            unavailable = true;
        }
    }

    internal void Accumulate(int scene, float[] original, float[] probabilities, float[] candidate, int lagMs, float[]? confirmation = null) {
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
            // Keep the same mask for both levels. Independently confirm the candidate still
            // has speech in those windows so a louder effect cannot substitute for a voice.
            if (probability >= .8 && confirmation != null) {
                var frame = (aligned + Frame / 2) / Frame;
                if (frame + FramesPerBlock <= confirmation.Length) {
                    var confidence = 0d;
                    for (int i = 0; i < FramesPerBlock; i++) confidence += confirmation[frame + i];
                    if (confidence / FramesPerBlock >= .5) confirmed++;
                }
            }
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

    internal DialogueMeasurement? Measure() => Enough ? new(Gap(item => item.Original)) : null;

    internal const string ImprovementLabel = "Dialogue improvement";
    internal EpisodeMediaCheck Compare(bool requireImprovement = false) {
        var label = requireImprovement ? ImprovementLabel : "Dialogue balance";
        bool? unknown = requireImprovement ? false : null;
        if (unavailable) return new(label, "The local voice detector is unavailable.", unknown);
        if (!Enough) return new(label, "Too few matched speech and non-speech passages to compare.", unknown);
        var before = Gap(item => item.Original);
        var after = Gap(item => item.Candidate);
        // A single new transient can change the upper percentile. Require a typical relative loss as well.
        var loss = Percentile(other.Select(item => item.Change), .5) - Percentile(speech.Select(item => item.Change), .5);
        var detail = $"Louder non-speech passages relative to typical speech: {before:+0.0;-0.0;0} → {after:+0.0;-0.0;0} dB.";
        if (requireImprovement) {
            // Confirm the gain within multiple scenes. A uniform volume change, a missing passage
            // or one loud transient must not qualify a different encoding for installation.
            var repeated = speech.GroupBy(item => item.Scene).Count(group => {
                var background = other.Where(item => item.Scene == group.Key).ToArray();
                return group.Count() >= 4 && background.Length >= 4
                    && Percentile(group.Select(item => item.Change), .5)
                        - Percentile(background.Select(item => item.Change), .5) >= MeaningfulChange;
            });
            if (confirmed < .8 * speech.Count)
                return new(label, detail + " Too few speech passages were confirmed in the candidate.", false);
            var improved = new DialogueMeasurement(before).Quiet && before - after >= MeaningfulChange
                && -loss >= MeaningfulChange && repeated >= 2
                && speech.Concat(other).All(item => item.Candidate > -90);
            return new(label, detail + $" Relative speech gain {-loss:+0.0;-0.0;0} dB. {repeated} scenes gained at least {MeaningfulChange} dB.", improved);
        }
        var quiet = new DialogueMeasurement(after).Quiet;
        var worse = quiet && after - before >= MeaningfulChange && loss >= MeaningfulChange;
        return new(label, detail + (worse ? " Dialogue may be harder to hear." : ""), worse ? false : quiet ? null : true);
    }

    public void Dispose() => detector?.Dispose();
}
