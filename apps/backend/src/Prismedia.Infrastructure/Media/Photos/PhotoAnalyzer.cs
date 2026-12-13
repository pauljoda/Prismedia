using Prismedia.Application.Jobs.Ports;
using Prismedia.Domain.Media;
using SkiaSharp;

namespace Prismedia.Infrastructure.Media.Photos;

/// <summary>Measures photos from their thumbnails, where every format and rotation is already resolved.</summary>
public sealed class PhotoAnalyzer : IPhotoAnalyzer {
    #region Static Variables

    /// <summary>Thumbnails narrower than this show too little to judge sharpness.</summary>
    private const int NarrowestJudged = 320;

    /// <summary>Side of the squares a photo is judged in, so one sharp subject is enough.</summary>
    private const int TileSize = 32;

    /// <summary>Neighbors on each side that the comparison blur averages.</summary>
    private const int BlurRadius = 3;

    /// <summary>Average step between neighbors below which a tile is empty, such as clear sky.</summary>
    private const double LeastDetail = 1;

    private const int FewestTiles = 4;
    private const double SharpestShare = 0.95;

    #endregion

    #region Actions

    /// <inheritdoc />
    public PhotoAnalysis? Analyze(string thumbnailPath) {
        using var decoded = SKBitmap.Decode(thumbnailPath);
        if (decoded is null || decoded.Width < PhotoSignature.CellsPerSide || decoded.Height < PhotoSignature.CellsPerSide) {
            return null;
        }

        var colors = decoded.Pixels;
        var gray = new float[colors.Length];
        for (var index = 0; index < gray.Length; index++) {
            var color = colors[index];
            gray[index] = color.Red * .299f + color.Green * .587f + color.Blue * .114f;
        }
        return new PhotoAnalysis(
            Signature(colors, decoded.Width, decoded.Height),
            decoded.Width < NarrowestJudged ? null : Sharpness(gray, decoded.Width, decoded.Height));
    }

    private static PhotoSignature Signature(SKColor[] colors, int width, int height) {
        const int side = PhotoSignature.CellsPerSide;
        Span<long> sums = stackalloc long[side * side * 3];
        Span<int> counts = stackalloc int[side * side];
        for (var y = 0; y < height; y++) {
            for (var x = 0; x < width; x++) {
                var cell = y * side / height * side + x * side / width;
                var color = colors[y * width + x];
                sums[cell * 3] += color.Red;
                sums[cell * 3 + 1] += color.Green;
                sums[cell * 3 + 2] += color.Blue;
                counts[cell]++;
            }
        }

        Span<byte> cells = stackalloc byte[sums.Length];
        for (var index = 0; index < cells.Length; index++) {
            cells[index] = (byte)((sums[index] + counts[index / 3] / 2) / counts[index / 3]);
        }
        return PhotoSignature.FromCells(cells);
    }

    /// <summary>
    /// Blurs the photo slightly and measures how much detail that removes. A crisp photo loses most of it,
    /// while one that was already blurred hardly changes, whatever its contrast. Both directions are
    /// measured on their own and the lower one counts, because camera shake blurs only one of them.
    /// </summary>
    private static int? Sharpness(float[] gray, int width, int height) {
        var across = DetailLost(gray, width, height, horizontal: true);
        var down = DetailLost(gray, width, height, horizontal: false);
        var lost = across is null || down is null ? across ?? down : Math.Min(across.Value, down.Value);
        return lost is { } share ? (int)Math.Round(Math.Clamp(share, 0, 1) * 100) : null;
    }

    private static double? DetailLost(float[] gray, int width, int height, bool horizontal) {
        var blurred = Blur(gray, width, height, horizontal);
        var step = horizontal ? 1 : width;
        var shares = new List<double>();
        for (var top = 0; top + TileSize < height; top += TileSize) {
            for (var left = 0; left + TileSize < width; left += TileSize) {
                double detail = 0, lost = 0;
                for (var y = top; y < top + TileSize; y++) {
                    for (var x = left; x < left + TileSize; x++) {
                        var index = y * width + x;
                        var before = Math.Abs(gray[index + step] - gray[index]);
                        detail += before;
                        lost += Math.Max(0, before - Math.Abs(blurred[index + step] - blurred[index]));
                    }
                }
                if (detail > LeastDetail * TileSize * TileSize) shares.Add(lost / detail);
            }
        }
        if (shares.Count < FewestTiles) return null;
        shares.Sort();
        return shares[(int)Math.Round((shares.Count - 1) * SharpestShare)];
    }

    private static float[] Blur(float[] gray, int width, int height, bool horizontal) {
        var blurred = new float[gray.Length];
        var (length, step) = horizontal ? (width, 1) : (height, width);
        for (var index = 0; index < gray.Length; index++) {
            var position = horizontal ? index % width : index / width;
            float sum = 0;
            for (var offset = -BlurRadius; offset <= BlurRadius; offset++) {
                sum += gray[index + (Math.Clamp(position + offset, 0, length - 1) - position) * step];
            }
            blurred[index] = sum / (BlurRadius * 2 + 1);
        }
        return blurred;
    }

    #endregion
}
