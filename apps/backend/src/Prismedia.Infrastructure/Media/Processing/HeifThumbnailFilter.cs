using System.Text.Json;

namespace Prismedia.Infrastructure.Media.Processing;

/// <summary>
/// Builds the ffmpeg filter graph that turns a HEIF photo into one upright, scaled frame. Phone cameras
/// encode the photo as a grid of tiles that ffmpeg exposes as separate streams; left alone it picks one
/// tile, the depth map, or the embedded preview instead of the photo.
/// </summary>
public static class HeifThumbnailFilter {
    /// <summary>Builds the graph from ffprobe's stream and stream-group report.</summary>
    /// <param name="image">The photo's container item and orientation.</param>
    /// <param name="probeJson">Output of ffprobe with streams and stream groups as JSON.</param>
    /// <param name="maxWidth">Maximum output width; the photo is never enlarged.</param>
    /// <returns>A complex filter graph, or null when the report does not contain the photo.</returns>
    public static string? Build(HeifPrimaryImage image, string probeJson, int maxWidth) {
        using var document = JsonDocument.Parse(probeJson);
        var source = TiledSource(document.RootElement, image.ItemId) ?? SingleSource(document.RootElement, image.ItemId);
        if (source is null) {
            return null;
        }

        var steps = image.Transforms
            .Select(FilterFor)
            .Append($"scale=w='min({maxWidth},iw)':h=-1");
        return source + string.Join(',', steps);
    }

    private static string? TiledSource(JsonElement report, uint itemId) {
        if (Find(report, "stream_groups", itemId) is not { } group || // prism-vocab: external
            !group.TryGetProperty("components", out var components) || // prism-vocab: external
            components.GetArrayLength() == 0) {
            return null;
        }

        var grid = components[0];
        var tiles = grid.GetProperty("subcomponents").EnumerateArray().ToArray(); // prism-vocab: external
        var crop = $"crop={Number(grid, "width")}:{Number(grid, "height")}:{Number(grid, "horizontal_offset")}:{Number(grid, "vertical_offset")},"; // prism-vocab: external
        var inputs = string.Concat(tiles.Select(tile => $"[0:{Number(tile, "stream_index")}]")); // prism-vocab: external
        if (tiles.Length == 1) {
            return inputs + crop;
        }

        var layout = string.Join('|', tiles.Select(tile =>
            $"{Number(tile, "tile_horizontal_offset")}_{Number(tile, "tile_vertical_offset")}")); // prism-vocab: external
        return $"{inputs}xstack=inputs={tiles.Length}:layout={layout},{crop}";
    }

    private static string? SingleSource(JsonElement report, uint itemId) =>
        Find(report, "streams", itemId) is { } stream ? $"[0:{Number(stream, "index")}]" : null; // prism-vocab: external

    private static JsonElement? Find(JsonElement report, string collection, uint itemId) {
        if (!report.TryGetProperty(collection, out var candidates)) {
            return null;
        }

        foreach (var candidate in candidates.EnumerateArray()) {
            if (candidate.TryGetProperty("id", out var id) && // prism-vocab: external
                string.Equals(id.GetString(), $"0x{itemId:x}", StringComparison.OrdinalIgnoreCase)) {
                return candidate;
            }
        }

        return null;
    }

    private static int Number(JsonElement element, string property) => element.GetProperty(property).GetInt32();

    private static string FilterFor(HeifTransform transform) => transform switch {
        HeifTransform.RotateCounterClockwise => "transpose=cclock",
        HeifTransform.RotateHalf => "hflip,vflip",
        HeifTransform.RotateClockwise => "transpose=clock",
        HeifTransform.FlipHorizontally => "hflip",
        HeifTransform.FlipVertically => "vflip",
        _ => throw new ArgumentOutOfRangeException(nameof(transform), transform, null)
    };
}
