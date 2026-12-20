namespace Prismedia.Infrastructure.Assistant;

/// <summary>Compares aligned luma samples on the same pixel grid. Measurements are evidence, not a codec ranking.</summary>
internal static class EpisodePicture {
    internal const int Width = 128, Height = 72, Frame = Width * Height, Count = 6;
    internal sealed record Sample(double Agreement, double DetailGain, bool FramingChanged, bool MotionChanged, bool Artifacts);

    internal static Sample Compare(byte[] left, byte[] right, byte[] reference, byte[] candidate, int width, int height) {
        var agreement = 1d;
        var lostMotion = 0;
        var newMotion = 0;
        var borders = 0;
        for (int offset = 0; offset < Frame * Count; offset += Frame) {
            var a = left.AsSpan(offset, Frame);
            var b = right.AsSpan(offset, Frame);
            agreement = Math.Min(agreement, Correlation(a, b));
            if (ChangedBorders(a, b)) borders++;
            if (offset == 0) continue;
            var originalMotion = Difference(a, left.AsSpan(offset - Frame, Frame));
            var candidateMotion = Difference(b, right.AsSpan(offset - Frame, Frame));
            if (originalMotion > 2 && candidateMotion < originalMotion * .18) lostMotion++;
            if (candidateMotion > 3 && candidateMotion > originalMotion * 4) newMotion++;
        }
        var before = Detail(reference, width, height);
        var after = Detail(candidate, width, height);
        return new(agreement, (after.Strength + .01) / (before.Strength + .01) - 1, borders >= 4,
            lostMotion >= 2 || newMotion >= 2,
            after.BlockRatio > Math.Max(1.9, before.BlockRatio * 1.5) || after.Combing > Math.Max(.008, before.Combing * 2));
    }

    private static double Difference(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) {
        long sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return (double)sum / a.Length;
    }

    private static double Correlation(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) {
        double x = 0, y = 0, xx = 0, yy = 0, xy = 0;
        for (int i = 0; i < a.Length; i++) {
            x += a[i]; y += b[i];
            xx += a[i] * a[i]; yy += b[i] * b[i]; xy += a[i] * b[i];
        }
        xx -= x * x / a.Length;
        yy -= y * y / b.Length;
        return Math.Min(xx, yy) <= a.Length * 64 ? 0 : (xy - x * y / a.Length) / Math.Sqrt(xx * yy);
    }

    private static bool ChangedBorders(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) {
        for (var side = 0; side < 4; side++)
            if (Math.Abs(Border(a, side) - Border(b, side)) >= (side < 2 ? 3 : 5)) return true;
        return false;
    }

    private static int Border(ReadOnlySpan<byte> image, int side) {
        var length = side < 2 ? Width : Height;
        var depth = side < 2 ? Height : Width;
        for (int i = 0; i < depth / 4; i++) {
            var line = side % 2 == 0 ? i : depth - i - 1;
            var bright = 0;
            for (int j = 0; j < length; j++)
                if (image[side < 2 ? line * Width + j : j * Width + line] > 24) bright++;
            if (bright > length / 20) return i;
        }
        return depth / 4;
    }

    // Ignore weak noise and isolated pixels. Reward high-frequency changes only when the next
    // row/column has an edge of the same polarity. Count periodic block edges and alternating lines separately.
    private static (double Strength, double BlockRatio, double Combing) Detail(byte[] pixels, int w, int h) {
        long strength = 0, blocks = 0, inside = 0, comb = 0;
        for (var y = 2; y < h - 2; y++) {
            for (var x = 2; x < w - 2; x++) {
                var i = y * w + x;
                var dx = pixels[i] - pixels[i - 1];
                var dy = pixels[i] - pixels[i - w];
                // Sharp intentional edges on a grid are common in animation and title cards.
                // Measure small discontinuities in flat regions, excluding high contrast boundaries.
                if (Math.Abs(dx) is >= 3 and <= 24 && Math.Abs(pixels[i + 1] - pixels[i]) < 3 && Math.Abs(pixels[i - 1] - pixels[i - 2]) < 3) {
                    if (x % 8 == 0) blocks++;
                    else inside++;
                }
                if (Math.Abs(dy) is >= 3 and <= 24 && Math.Abs(pixels[i + w] - pixels[i]) < 3 && Math.Abs(pixels[i - w] - pixels[i - 2 * w]) < 3) {
                    if (y % 8 == 0) blocks++;
                    else inside++;
                }
                if (dy * (pixels[i] - pixels[i + w]) > 400 && Math.Abs(pixels[i] - pixels[i - 2 * w]) < 10
                    && Math.Abs(pixels[i] - pixels[i + 2 * w]) < 10) comb++;
                if (dx * (pixels[i + w] - pixels[i + w - 1]) > 100)
                    strength += Math.Min(60, Math.Abs(dx - (pixels[i + 1] - pixels[i])));
                if (dy * (pixels[i + 1] - pixels[i + 1 - w]) > 100)
                    strength += Math.Min(60, Math.Abs(dy - (pixels[i + w] - pixels[i])));
            }
        }
        return ((double)strength / pixels.Length, blocks > pixels.Length * .001 ? 7d * blocks / (inside + 1) : 0, (double)comb / pixels.Length);
    }
}
