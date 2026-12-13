using System.Buffers.Binary;
using System.Numerics;

namespace Prismedia.Domain.Media;

/// <summary>
/// Short summary of what a photo looks like, for finding copies and repeated shots without opening the
/// files. It keeps the direction in which brightness changes across a coarse grid, which survives resizing
/// and compression, and the average colors of nine areas, which tells apart pictures of the same shape.
/// </summary>
public sealed class PhotoSignature {
    #region Static Variables

    /// <summary>Cells along each side of the grid a signature is built from.</summary>
    public const int CellsPerSide = 9;

    /// <summary>Number of bytes in a stored signature.</summary>
    public const int Length = sizeof(ulong) * 2 + ColorLength;

    private const int Channels = 3;
    private const int AreasPerSide = 3;
    private const int ColorLength = AreasPerSide * AreasPerSide * Channels;
    private const int Steps = CellsPerSide - 1;

    // Limits measured on photographs: resized and recompressed copies stay within the first pair, while no
    // two different photographs came close to it. Shots of one scene stay within the second pair, which about
    // one in a thousand unrelated pairs also meets, so it is only meaningful for photos taken moments apart.
    private const int SamePictureShape = 12;
    private const int SamePictureColor = 8;
    private const int SameSceneShape = 48;
    private const int SameSceneColor = 45;

    /// <summary>Smallest brightness range that gives a picture a recognizable shape.</summary>
    private const int PlainRange = 10;

    #endregion

    #region Variables

    private readonly ulong _across;
    private readonly ulong _down;
    private readonly byte[] _colors;

    /// <summary>True for a nearly uniform picture, such as a covered lens, that looks like any other.</summary>
    public bool IsPlain { get; }

    #endregion

    #region Constructors

    private PhotoSignature(ulong across, ulong down, byte[] colors) {
        _across = across;
        _down = down;
        _colors = colors;
        IsPlain = across == 0 && down == 0;
    }

    /// <summary>Builds the signature of a picture reduced to a grid of average colors.</summary>
    /// <param name="cells">Red, green, and blue of each cell, row by row.</param>
    public static PhotoSignature FromCells(ReadOnlySpan<byte> cells) {
        if (cells.Length != CellsPerSide * CellsPerSide * Channels) {
            throw new ArgumentException($"A signature needs {CellsPerSide} by {CellsPerSide} colors.", nameof(cells));
        }

        Span<int> brightness = stackalloc int[CellsPerSide * CellsPerSide];
        Span<int> areas = stackalloc int[ColorLength];
        var (darkest, brightest) = (int.MaxValue, int.MinValue);
        for (var cell = 0; cell < brightness.Length; cell++) {
            var color = cells.Slice(cell * Channels, Channels);
            brightness[cell] = (color[0] * 299 + color[1] * 587 + color[2] * 114) / 1000;
            darkest = Math.Min(darkest, brightness[cell]);
            brightest = Math.Max(brightest, brightness[cell]);
            var area = cell / CellsPerSide / AreasPerSide * AreasPerSide + cell % CellsPerSide / AreasPerSide;
            for (var channel = 0; channel < Channels; channel++) areas[area * Channels + channel] += color[channel];
        }

        var colors = new byte[ColorLength];
        for (var index = 0; index < colors.Length; index++) {
            colors[index] = (byte)(areas[index] / (AreasPerSide * AreasPerSide));
        }
        if (brightest - darkest < PlainRange) return new PhotoSignature(0, 0, colors);

        ulong across = 0, down = 0;
        for (var row = 0; row < Steps; row++) {
            for (var column = 0; column < Steps; column++) {
                var cell = row * CellsPerSide + column;
                var bit = 1UL << (row * Steps + column);
                if (brightness[cell + 1] > brightness[cell]) across |= bit;
                if (brightness[cell + CellsPerSide] > brightness[cell]) down |= bit;
            }
        }
        return new PhotoSignature(across, down, colors);
    }

    /// <summary>Restores a stored signature, or returns null when the value is not one.</summary>
    public static PhotoSignature? FromBytes(ReadOnlySpan<byte> value) =>
        value.Length == Length
            ? new PhotoSignature(
                BinaryPrimitives.ReadUInt64LittleEndian(value),
                BinaryPrimitives.ReadUInt64LittleEndian(value[sizeof(ulong)..]),
                value[(sizeof(ulong) * 2)..].ToArray())
            : null;

    #endregion

    #region Actions - Comparing

    /// <summary>Returns the signature as stored.</summary>
    public byte[] ToBytes() {
        var value = new byte[Length];
        BinaryPrimitives.WriteUInt64LittleEndian(value, _across);
        BinaryPrimitives.WriteUInt64LittleEndian(value.AsSpan(sizeof(ulong)), _down);
        _colors.CopyTo(value, sizeof(ulong) * 2);
        return value;
    }

    /// <summary>Number of grid steps at which brightness changes in different directions.</summary>
    public int DistanceTo(PhotoSignature other) =>
        BitOperations.PopCount(_across ^ other._across) + BitOperations.PopCount(_down ^ other._down);

    /// <summary>Whether both are one picture, possibly resized or saved again.</summary>
    public bool IsSamePictureAs(PhotoSignature other) =>
        !IsPlain && !other.IsPlain && IsWithin(other, SamePictureShape, SamePictureColor);

    /// <summary>Whether both show the same scene. Only meaningful for photos taken moments apart.</summary>
    public bool IsSameSceneAs(PhotoSignature other) => IsWithin(other, SameSceneShape, SameSceneColor);

    /// <summary>
    /// Parts of the signature that a copy almost always shares at least one of, so copies can be looked up
    /// instead of comparing every photo with every other.
    /// </summary>
    internal IEnumerable<(int Part, ushort Value)> LookupKeys() {
        const int bits = 16;
        for (var part = 0; part < sizeof(ulong) / sizeof(ushort); part++) {
            yield return (part * 2, (ushort)(_across >> (part * bits)));
            yield return (part * 2 + 1, (ushort)(_down >> (part * bits)));
        }
    }

    private bool IsWithin(PhotoSignature other, int shape, int color) {
        if (DistanceTo(other) > shape) return false;
        for (var index = 0; index < ColorLength; index++) {
            if (Math.Abs(_colors[index] - other._colors[index]) > color) return false;
        }
        return true;
    }

    #endregion
}
