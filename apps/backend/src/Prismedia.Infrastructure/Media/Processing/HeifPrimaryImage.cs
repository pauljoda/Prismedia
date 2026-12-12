using System.Buffers.Binary;
using System.Text;

namespace Prismedia.Infrastructure.Media.Processing;

/// <summary>One display transform stored with a HEIF image, in the order it must be applied.</summary>
public enum HeifTransform {
    /// <summary>Rotate a quarter turn counter-clockwise.</summary>
    RotateCounterClockwise,

    /// <summary>Rotate a half turn.</summary>
    RotateHalf,

    /// <summary>Rotate a quarter turn clockwise.</summary>
    RotateClockwise,

    /// <summary>Mirror left to right.</summary>
    FlipHorizontally,

    /// <summary>Mirror top to bottom.</summary>
    FlipVertically
}

/// <summary>
/// Identifies the photo inside a HEIF container. Phone cameras store the photo next to a preview,
/// a depth map, and gain maps, and record its orientation as item properties that ffprobe does not
/// report, so the container's own tables are the only way to tell which image to show and which way up.
/// </summary>
/// <param name="ItemId">Container item id of the photo; ffprobe reports it as the stream or stream-group id.</param>
/// <param name="Transforms">Display transforms to apply after decoding, in order.</param>
public sealed record HeifPrimaryImage(uint ItemId, IReadOnlyList<HeifTransform> Transforms) {
    private const int MaximumMetadataBytes = 16 * 1024 * 1024;
    private const int BoxHeaderBytes = 8;

    /// <summary>File extensions of HEIF still images.</summary>
    public static bool IsHeifFile(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".heic" or ".heif";

    /// <summary>Reads the primary image description, or null when the file is not a readable HEIF container.</summary>
    public static HeifPrimaryImage? Read(string path) {
        try {
            using var stream = File.OpenRead(path);
            return ReadMetadata(stream) is { } metadata ? Parse(metadata) : null;
        } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException or IndexOutOfRangeException) {
            return null;
        }
    }

    private static byte[]? ReadMetadata(Stream stream) {
        Span<byte> header = stackalloc byte[16];
        while (stream.ReadAtLeast(header[..BoxHeaderBytes], BoxHeaderBytes, throwOnEndOfStream: false) == BoxHeaderBytes) {
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            var type = Encoding.ASCII.GetString(header.Slice(4, 4));
            long headerSize = BoxHeaderBytes;
            if (size == 1) {
                stream.ReadExactly(header.Slice(BoxHeaderBytes, 8));
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(header[BoxHeaderBytes..]);
                headerSize = 16;
            }

            var contentSize = size == 0 ? stream.Length - stream.Position : size - headerSize;
            if (contentSize < 0) {
                return null;
            }

            if (type == "meta") { // prism-vocab: external
                if (contentSize > MaximumMetadataBytes) {
                    return null;
                }

                var content = new byte[contentSize];
                stream.ReadExactly(content);
                return content;
            }

            stream.Seek(contentSize, SeekOrigin.Current);
        }

        return null;
    }

    private static HeifPrimaryImage? Parse(ReadOnlySpan<byte> metadata) {
        // "meta" is a full box: four bytes of version and flags precede its children.
        var children = metadata[4..];
        if (Child(children, "pitm") is not { } primary || Child(children, "iprp") is not { } properties) { // prism-vocab: external
            return null;
        }

        var primaryBox = children[primary];
        var itemId = primaryBox[0] == 0
            ? BinaryPrimitives.ReadUInt16BigEndian(primaryBox[4..])
            : BinaryPrimitives.ReadUInt32BigEndian(primaryBox[4..]);

        var propertiesBox = children[properties];
        if (Child(propertiesBox, "ipco") is not { } container || Child(propertiesBox, "ipma") is not { } associations) { // prism-vocab: external
            return null;
        }

        var transforms = new List<HeifTransform>();
        var containerBox = propertiesBox[container];
        var definitions = Children(containerBox);
        foreach (var index in PropertyIndexes(propertiesBox[associations], itemId)) {
            if (index >= 1 && index <= definitions.Count) {
                var (type, range) = definitions[index - 1];
                if (Transform(type, containerBox[range]) is { } transform) {
                    transforms.Add(transform);
                }
            }
        }

        return new HeifPrimaryImage(itemId, transforms);
    }

    private static HeifTransform? Transform(string type, ReadOnlySpan<byte> content) => type switch {
        "irot" => (content[0] & 3) switch { // prism-vocab: external
            1 => HeifTransform.RotateCounterClockwise,
            2 => HeifTransform.RotateHalf,
            3 => HeifTransform.RotateClockwise,
            _ => null
        },
        "imir" => (content[0] & 1) == 1 ? HeifTransform.FlipHorizontally : HeifTransform.FlipVertically, // prism-vocab: external
        _ => null
    };

    private static List<int> PropertyIndexes(ReadOnlySpan<byte> associations, uint itemId) {
        var version = associations[0];
        var wideIndexes = (associations[3] & 1) == 1;
        var entryCount = BinaryPrimitives.ReadUInt32BigEndian(associations[4..]);
        var offset = 8;
        var indexes = new List<int>();
        for (var entry = 0; entry < entryCount; entry++) {
            var entryItem = version == 0
                ? BinaryPrimitives.ReadUInt16BigEndian(associations[offset..])
                : BinaryPrimitives.ReadUInt32BigEndian(associations[offset..]);
            offset += version == 0 ? 2 : 4;
            var associationCount = associations[offset++];
            for (var association = 0; association < associationCount; association++) {
                // The top bit marks an essential property; the remaining bits are its 1-based index.
                var index = wideIndexes
                    ? BinaryPrimitives.ReadUInt16BigEndian(associations[offset..]) & 0x7FFF
                    : associations[offset] & 0x7F;
                offset += wideIndexes ? 2 : 1;
                if (entryItem == itemId) {
                    indexes.Add(index);
                }
            }
        }

        return indexes;
    }

    private static Range? Child(ReadOnlySpan<byte> content, string type) {
        foreach (var (childType, range) in Children(content)) {
            if (childType == type) {
                return range;
            }
        }

        return null;
    }

    private static List<(string Type, Range Content)> Children(ReadOnlySpan<byte> content) {
        var boxes = new List<(string, Range)>();
        var offset = 0;
        while (offset + BoxHeaderBytes <= content.Length) {
            var size = (long)BinaryPrimitives.ReadUInt32BigEndian(content[offset..]);
            if (size == 0) {
                size = content.Length - offset;
            }
            if (size < BoxHeaderBytes || offset + size > content.Length) {
                break;
            }

            boxes.Add((
                Encoding.ASCII.GetString(content.Slice(offset + 4, 4)),
                new Range(offset + BoxHeaderBytes, (int)(offset + size))));
            offset += (int)size;
        }

        return boxes;
    }
}
