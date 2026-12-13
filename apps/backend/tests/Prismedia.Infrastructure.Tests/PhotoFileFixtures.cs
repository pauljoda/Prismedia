using System.Buffers.Binary;
using System.Text;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Builds the smallest photo and clip files that carry real camera metadata structures.</summary>
internal static class PhotoFileFixtures {
    private const ushort AsciiType = 2;
    private const ushort ShortType = 3;
    private const ushort RationalType = 5;
    private const int HeaderBytes = 8;

    /// <summary>One EXIF value, already encoded for its type.</summary>
    internal sealed record Tag(ushort Id, ushort Type, int Count, byte[] Value);

    internal static Tag Text(ushort id, string value) =>
        new(id, AsciiType, value.Length + 1, [.. Encoding.ASCII.GetBytes(value), 0]);

    internal static Tag Number(ushort id, ushort value) => new(id, ShortType, 1, [.. Big(value), 0, 0]);

    internal static Tag Fractions(ushort id, params (uint Top, uint Bottom)[] values) =>
        new(id, RationalType, values.Length, values.SelectMany(value => Big(value.Top).Concat(Big(value.Bottom))).ToArray());

    /// <summary>Encodes a JPEG whose header states the given size and whose EXIF block holds the given tags.</summary>
    internal static byte[] Jpeg(ushort width, ushort height, Tag[] main, Tag[]? exposure = null, Tag[]? location = null) {
        byte[] exif = [.. "Exif\0\0"u8, .. Exif(main, exposure ?? [], location ?? [])];
        return [
            0xFF, 0xD8,
            0xFF, 0xE1, .. Big((ushort)(exif.Length + 2)), .. exif,
            0xFF, 0xC0, 0, 11, 8, .. Big(height), .. Big(width), 1, 1, 0x11, 0,
            0xFF, 0xDA, 0, 2,
            0xFF, 0xD9
        ];
    }

    /// <summary>Encodes a QuickTime clip turned a quarter turn, as a phone held upright stores it.</summary>
    internal static byte[] SidewaysClip(ushort width, ushort height, uint createdUtcSeconds, params (string Key, string Value)[] metadata) {
        byte[] movieHeader = [
            0, 0, 0, 0, .. Big(createdUtcSeconds), .. Big(createdUtcSeconds), .. Big(600u), .. Big(1500u),
            .. Big(0x10000u), 1, 0, .. new byte[10], .. Matrix(0x10000, 0, 0, 0x10000), .. new byte[24], .. Big(2u)
        ];
        byte[] trackHeader = [
            0, 0, 0, 3, .. new byte[8], .. Big(1u), .. new byte[4], .. Big(1500u), .. new byte[16],
            .. Matrix(0, 0x10000, unchecked((uint)-0x10000), 0), .. Big((uint)width << 16), .. Big((uint)height << 16)
        ];
        return [
            .. Box("ftyp", [.. "qt  "u8, 0, 0, 0, 0, .. "qt  "u8]),
            .. Box("moov", [
                .. Box("mvhd", movieHeader),
                .. Box("trak", Box("tkhd", trackHeader)),
                .. Box("meta", [
                    .. Box("hdlr", [.. new byte[8], .. "mdta"u8, .. new byte[13]]),
                    .. Box("keys", [0, 0, 0, 0, .. Big((uint)metadata.Length),
                        .. metadata.SelectMany(entry => Box("mdta", Encoding.ASCII.GetBytes(entry.Key)))]),
                    .. Box("ilst", metadata.SelectMany((entry, index) => Box(
                        Big((uint)index + 1),
                        Box("data", [0, 0, 0, 1, 0, 0, 0, 0, .. Encoding.UTF8.GetBytes(entry.Value)]))).ToArray())
                ])
            ])
        ];
    }

    private static byte[] Exif(Tag[] main, Tag[] exposure, Tag[] location) {
        // The main directory points at the other two, so its own size has to be settled first.
        var pointers = (exposure.Length > 0 ? 1 : 0) + (location.Length > 0 ? 1 : 0);
        var exposureAt = HeaderBytes + DirectoryBytes(main) + pointers * 12;
        var locationAt = exposureAt + (exposure.Length > 0 ? DirectoryBytes(exposure) : 0);
        var linked = main.ToList();
        if (exposure.Length > 0) linked.Add(new Tag(0x8769, 4, 1, Big((uint)exposureAt)));
        if (location.Length > 0) linked.Add(new Tag(0x8825, 4, 1, Big((uint)locationAt)));
        return [
            .. "MM"u8, 0, 42, .. Big((uint)HeaderBytes),
            .. DirectoryOf(linked.ToArray(), HeaderBytes),
            .. exposure.Length > 0 ? DirectoryOf(exposure, exposureAt) : [],
            .. location.Length > 0 ? DirectoryOf(location, locationAt) : []
        ];
    }

    private static int DirectoryBytes(Tag[] tags) =>
        2 + tags.Length * 12 + 4 + tags.Where(tag => tag.Value.Length > 4).Sum(tag => tag.Value.Length);

    private static byte[] DirectoryOf(Tag[] tags, int start) {
        var entries = new List<byte>(Big((ushort)tags.Length));
        var values = new List<byte>();
        var valuesAt = start + 2 + tags.Length * 12 + 4;
        foreach (var tag in tags.OrderBy(tag => tag.Id)) {
            entries.AddRange([.. Big(tag.Id), .. Big(tag.Type), .. Big((uint)tag.Count)]);
            if (tag.Value.Length <= 4) {
                entries.AddRange([.. tag.Value, .. new byte[4 - tag.Value.Length]]);
            } else {
                entries.AddRange(Big((uint)(valuesAt + values.Count)));
                values.AddRange(tag.Value);
            }
        }

        return [.. entries, 0, 0, 0, 0, .. values];
    }

    private static byte[] Matrix(uint a, uint b, uint c, uint d) =>
        [.. Big(a), .. Big(b), .. Big(0u), .. Big(c), .. Big(d), .. Big(0u), .. Big(0u), .. Big(0u), .. Big(0x40000000u)];

    private static byte[] Box(string type, byte[] content) => Box(Encoding.ASCII.GetBytes(type), content);

    private static byte[] Box(byte[] type, byte[] content) => [.. Big((uint)(content.Length + 8)), .. type, .. content];

    private static byte[] Big(ushort value) => [(byte)(value >> 8), (byte)value];

    private static byte[] Big(uint value) {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }
}
