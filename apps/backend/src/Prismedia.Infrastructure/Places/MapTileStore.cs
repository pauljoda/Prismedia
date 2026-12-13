using System.Buffers.Binary;
using Prismedia.Application.Places;
using Prismedia.Domain.Entities;

namespace Prismedia.Infrastructure.Places;

/// <summary>
/// Reads map tiles from the files that ship with the server. Each file starts with the number of tiles, then
/// lists the id, position, and length of every tile in order of id, and then holds the tiles themselves.
/// </summary>
public sealed class MapTileStore : IMapTileStore {
    private const int HeaderLength = 4;
    private const int EntryLength = 12;

    /// <summary>Deepest zoom any tile id can be computed for without overflowing.</summary>
    private const int MaximumZoom = 14;

    private readonly Dictionary<MapLayer, Lazy<byte[]>> _files = Enum.GetValues<MapLayer>()
        .ToDictionary(layer => layer, layer => new Lazy<byte[]>(() => Load(layer)));

    /// <inheritdoc />
    public ReadOnlyMemory<byte>? Read(MapLayer layer, int zoom, int column, int row) {
        if (zoom is < 0 or > MaximumZoom || column < 0 || row < 0 || column >= 1 << zoom || row >= 1 << zoom) return null;

        var file = _files[layer].Value;
        var id = (uint)(((1L << 2 * zoom) - 1) / 3 + ((long)row << zoom) + column);
        var count = (int)Number(file, 0);
        var (low, high) = (0, count - 1);
        while (low <= high) {
            var middle = (low + high) / 2;
            var entry = HeaderLength + middle * EntryLength;
            var found = Number(file, entry);
            if (found == id) {
                return file.AsMemory(
                    HeaderLength + count * EntryLength + (int)Number(file, entry + 4),
                    (int)Number(file, entry + 8));
            }
            if (found < id) low = middle + 1;
            else high = middle - 1;
        }
        return null;
    }

    private static uint Number(byte[] file, int position) =>
        BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(position));

    private static byte[] Load(MapLayer layer) {
        var name = $"Data.{layer.ToCode()}.tiles";
        using var stream = typeof(MapTileStore).Assembly.GetManifestResourceStream(typeof(MapTileStore), name)
            ?? throw new InvalidOperationException($"The map file {name} is missing from the build.");
        var file = new byte[stream.Length];
        stream.ReadExactly(file);
        return file;
    }
}
