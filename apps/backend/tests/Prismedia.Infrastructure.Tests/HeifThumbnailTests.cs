using System.Buffers.Binary;
using System.Text;
using Prismedia.Infrastructure.Media.Processing;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// Phone photos carry a preview, a depth map, and dozens of tiles beside the photo, so a thumbnail must
/// name the photo explicitly and restore its orientation.
/// </summary>
public sealed class HeifThumbnailTests : IDisposable {
    private const uint PhotoItem = 49;
    private const uint DepthMapItem = 51;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"prismedia-heif-{Guid.NewGuid():N}.heic");

    [Fact]
    public void ReadsThePrimaryPhotoAndItsOrientation() {
        File.WriteAllBytes(_path, Container(
            properties: [Box("ispe", new byte[12]), Box("irot", [3]), Box("imir", [1]), Box("irot", [2])],
            associations: [(DepthMapItem, [4]), (PhotoItem, [1, 2, 3])]));

        var image = HeifPrimaryImage.Read(_path);

        Assert.Equal(PhotoItem, image?.ItemId);
        Assert.Equal([HeifTransform.RotateClockwise, HeifTransform.FlipHorizontally], image?.Transforms);
    }

    [Fact]
    public void IgnoresFilesThatAreNotHeifContainers() {
        File.WriteAllText(_path, "not a photo");

        Assert.Null(HeifPrimaryImage.Read(_path));
    }

    [Fact]
    public void StitchesThePhotoTilesInsteadOfUsingAnotherEmbeddedImage() {
        const string report = """
            {
              "streams": [{ "index": 2, "id": "0x32" }, { "index": 3, "id": "0x33" }],
              "stream_groups": [{
                "id": "0x31",
                "components": [{
                  "width": 900, "height": 500, "horizontal_offset": 0, "vertical_offset": 0,
                  "subcomponents": [
                    { "stream_index": 0, "tile_horizontal_offset": 0, "tile_vertical_offset": 0 },
                    { "stream_index": 1, "tile_horizontal_offset": 512, "tile_vertical_offset": 0 }
                  ]
                }]
              }]
            }
            """;

        var filter = HeifThumbnailFilter.Build(
            new HeifPrimaryImage(PhotoItem, [HeifTransform.RotateClockwise]), report, maxWidth: 640);

        Assert.Equal(
            "[0:0][0:1]xstack=inputs=2:layout=0_0|512_0,crop=900:500:0:0,transpose=clock,scale=w='min(640,iw)':h=-1",
            filter);
    }

    [Fact]
    public void UsesThePhotoStreamWhenItIsNotTiled() {
        const string report = """{ "streams": [{ "index": 0, "id": "0x33" }, { "index": 1, "id": "0x31" }] }""";

        Assert.Equal(
            "[0:1]scale=w='min(640,iw)':h=-1",
            HeifThumbnailFilter.Build(new HeifPrimaryImage(PhotoItem, []), report, maxWidth: 640));
        Assert.Null(HeifThumbnailFilter.Build(new HeifPrimaryImage(7, []), report, maxWidth: 640));
    }

    public void Dispose() => File.Delete(_path);

    private static byte[] Container(byte[][] properties, (uint Item, byte[] Indexes)[] associations) {
        var entries = associations.SelectMany(entry =>
            BigEndian((ushort)entry.Item).Append((byte)entry.Indexes.Length).Concat(entry.Indexes));
        return [
            .. Box("ftyp", Encoding.ASCII.GetBytes("heic0000mif1")),
            .. Box("meta", [
                0, 0, 0, 0,
                .. Box("pitm", [0, 0, 0, 0, .. BigEndian((ushort)PhotoItem)]),
                .. Box("iprp", [
                    .. Box("ipco", properties.SelectMany(property => property).ToArray()),
                    .. Box("ipma", [0, 0, 0, 0, 0, 0, 0, (byte)associations.Length, .. entries])
                ])
            ])
        ];
    }

    private static byte[] Box(string type, byte[] content) {
        var size = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, (uint)(content.Length + 8));
        return [.. size, .. Encoding.ASCII.GetBytes(type), .. content];
    }

    private static byte[] BigEndian(ushort value) => [(byte)(value >> 8), (byte)value];
}
