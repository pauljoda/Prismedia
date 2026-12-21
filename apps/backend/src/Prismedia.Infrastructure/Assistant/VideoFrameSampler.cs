using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Media.Persistence;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Processes;
using SkiaSharp;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Samples a single catalogued local video. No persistent stills, subtitles, sound or image tags.</summary>
internal sealed class VideoFrameSampler(PrismediaDbContext db, ProcessExecutor processes, MediaToolOptions tools) {
    internal sealed record Source(string Path, double Duration, string Stamp);
    private sealed record Shot(IdentificationSample Sample, int[] Grid, int Contrast);
    // prism-vocab: external ffmpeg input demuxers. Never accept playlists or network protocols.
    internal const string Containers = "matroska,webm,mov,mp4,m4a,3gp,3g2,mj2,avi,mpegts,mpeg,flv,ogg";

    internal async Task<Source?> SourceAsync(Guid id, bool adult, CancellationToken token) {
        var video = StreamKind.Video.ToCode();
        var sources = await (from s in db.MediaSources
            join f in db.EntityFiles on s.EntityFileId equals f.Id
            join rollup in db.EntityRollups on s.EntityId equals rollup.EntityId
            join root in db.LibraryRoots on rollup.EffectiveLibraryRootId equals root.Id
            where s.EntityId == id && f.EntityId == id && f.Path == s.Path && f.Role == EntityFileRole.Source
                && root.Enabled && root.ScanVideos && (adult || !root.IsNsfw && !rollup.EffectiveIsNsfw)
                && !db.EntityFiles.Any(other => other.Id != f.Id && other.Role == EntityFileRole.Source && (other.EntityId == id || other.Path == f.Path))
                && !db.MediaSources.Any(other => other.Id != s.Id && (other.EntityId == id || other.Path == s.Path))
                && db.MediaStreams.Count(t => t.MediaSourceId == s.Id && t.Type == video) == 1
            select new { s.Id, f.Path, s.DurationSeconds, s.SizeBytes, s.UpdatedAt, File = f.Id, FileSize = f.SizeBytes,
                FileUpdated = f.UpdatedAt, Root = root.Path, root.Recursive, RootId = root.Id }).Take(2).ToArrayAsync(token);
        if (sources is not [var row] || row.DurationSeconds is not (>= 6 and <= 86400) ||
            !Path.IsPathFullyQualified(row.Path) || !Path.IsPathFullyQualified(row.Root) || Path.GetFullPath(row.Path) != row.Path ||
            row.Path.Contains('\\') && !OperatingSystem.IsWindows() ||
            !LibraryScanPathRules.IsPathUnderRoot(row.Path, row.Root) ||
            !row.Recursive && !LibraryScanPathRules.IsDirectChildPath(row.Path, row.Root)) return null;
        try {
            var file = new FileInfo(row.Path);
            if (!file.Exists || file.Length <= 0 || file.LinkTarget != null ||
                file.Length != row.FileSize || row.SizeBytes != null && file.Length != row.SizeBytes) return null;
            var parent = file.Directory;
            while (parent != null && parent.FullName != Path.TrimEndingDirectorySeparator(Path.GetFullPath(row.Root))) {
                if (parent.LinkTarget != null) return null;
                parent = parent.Parent;
            }
            if (parent == null || parent.LinkTarget != null) return null;
            var stamp = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { row, file.LastWriteTimeUtc, file.Length }));
            return new(row.Path, row.DurationSeconds.Value, Convert.ToHexString(stamp));
        } catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return null; }
    }

    internal async Task<IdentificationSample[]> SampleAsync(Source source, CancellationToken token, int[]? scenePoints = null) {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(22));
        var folder = Directory.CreateTempSubdirectory();
        try {
            var output = Path.Combine(folder.FullName, "sample.jpg");
            var duration = source.Duration;
            var opening = Math.Min(duration * .35, 130);
            var shots = new List<Shot>();
            // Scan several opening and closing positions locally. Preserve room for a scene and credits.
            foreach (var point in scenePoints ?? new[] { .04 * opening, .16 * opening, .34 * opening, .57 * opening,
                .8 * opening, opening, duration * .53, duration - Math.Min(50, duration * .14), duration - Math.Min(14, duration * .06) }
                .Select(t => Math.Max(1, (int)t)).Distinct()) {
                File.Delete(output);
                var result = await processes.RunAsync(tools.FfmpegPath, ["-nostdin", "-v", "error", "-threads", "1",
                    "-protocol_whitelist", "file", "-format_whitelist", Containers, "-ss", point.ToString(CultureInfo.InvariantCulture),
                    "-i", source.Path, "-map", "0:V:0", "-map_metadata", "-1", "-an", "-sn", "-dn", "-frames:v", "1",
                    "-filter_threads", "1", "-vf", "scale=w='min(640,480*dar)':h='min(480,640/dar)',setsar=1",
                    "-q:v", "3", "-threads", "1", output], null, limit.Token, lowPriority: true);
                var file = new FileInfo(output);
                if (result.ExitCode != 0 || !file.Exists || file.Length is 0 or > 512 * 1024) continue;
                var shot = Measure(new(point, await File.ReadAllBytesAsync(output, limit.Token)));
                if (shot != null && !shots.Any(other => other.Grid.Zip(shot.Grid, (x, y) => Math.Abs(x - y)).Average() < 5))
                    shots.Add(shot);
            }
            if (scenePoints != null) return shots.Select(s => s.Sample).ToArray();
            return shots.GroupBy(s => s.Sample.Seconds <= opening ? 0 : s.Sample.Seconds < duration * .8 ? 1 : 2)
                .SelectMany(g => g.OrderByDescending(s => s.Contrast).Take(g.Key == 0 ? 3 : 1))
                .Select(s => s.Sample).OrderBy(s => s.Seconds).ToArray();
        } finally { folder.Delete(recursive: true); }
    }

    private static Shot? Measure(IdentificationSample sample) {
        using var bitmap = SKBitmap.Decode(sample.Jpeg);
        if (bitmap == null || bitmap.Width < 32 || bitmap.Height < 18) return null;
        var grid = new int[96 * 54];
        var edges = 0;
        for (var i = 0; i < grid.Length; i++) {
            var color = bitmap.GetPixel(i % 96 * bitmap.Width / 96, i / 96 * bitmap.Height / 54);
            grid[i] = (color.Red * 3 + color.Green * 6 + color.Blue) / 10;
            if (i % 96 != 0 && Math.Abs(grid[i] - grid[i - 1]) > 70) edges++;
        }
        return grid.Max() - grid.Min() < 32 ? null : new(sample, grid, edges);
    }
}
