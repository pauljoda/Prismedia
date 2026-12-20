using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

public sealed partial class EpisodeRecovery {
    // At most one interactive pair per API process. No unbounded queue of full-file reads.
    private static readonly SemaphoreSlim Decoder = new(1);

    internal static bool CanCompare(EpisodeUpgradeRow row, Receipt? receipt, DateTimeOffset now) =>
        row.ExpiredAt == null && (row.InstalledAt ?? row.CreatedAt) > now.AddDays(-RetentionDays)
        && (row.InstalledAt != null || receipt?.Incoming != null)
        && receipt?.Review?.Checks.Any(check => check.Seconds.HasValue) == true;

    /// <inheritdoc />
    public async Task<EpisodeEvidence?> CompareAsync(Guid seriesId, Guid childId, bool hideNsfw, CancellationToken token) {
        if (!user.IsAdmin || !await Decoder.WaitAsync(0, token)) return null;
        try {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
            budget.CancelAfter(TimeSpan.FromMinutes(3));
            var ct = budget.Token;
            var row = await db.EpisodeUpgrades.AsNoTracking().SingleOrDefaultAsync(item =>
                item.ChildId == childId && item.SeriesId == seriesId && item.ReceiptJson != null, ct);
            if (row is null) return null;
            var receipt = Read(row);
            if (!CanCompare(row, receipt, clock.GetUtcNow()) || !await VisibleAsync()) return null;
            var before = row.InstalledAt == null ? receipt.Path : receipt.Backup;
            var after = row.InstalledAt == null ? receipt.Incoming! : row.RestoredAt == null ? receipt.Path : receipt.Retired;
            if (!Path.IsPathFullyQualified(before) || !Path.IsPathFullyQualified(after)) return null;
            await using var protection = await guard.EnterAsync([before, after], ct);
            var left = new FileInfo(before);
            var right = new FileInfo(after);
            if (!left.Exists || !right.Exists || await HashAsync(before, ct) != receipt.Original
                || await HashAsync(after, ct) != receipt.Installed) return null;
            var result = await scenes.SamplesAsync(before, after, receipt.Review!, ct);
            if (!CanCompare(row, receipt, clock.GetUtcNow()) || !Unchanged(left) || !Unchanged(right) || !await VisibleAsync()
                || !await db.EpisodeUpgrades.AnyAsync(item => item.ChildId == childId && item.ReceiptJson == row.ReceiptJson
                    && item.InstalledAt == row.InstalledAt && item.RestoredAt == row.RestoredAt && item.ExpiredAt == null, ct)) return null;
            return result;

            async Task<bool> VisibleAsync() => !await db.DisabledAi().AnyAsync(ct)
                && (await reader.ReadAsync(seriesId, hideNsfw, false, ct))?.Episodes.Any(item =>
                    item.Id == row.EpisodeId && item.Sources == 1 && !item.SharedSource) == true && await SoleOwnerAsync(row, receipt, ct);
        } catch (OperationCanceledException) when (!token.IsCancellationRequested) {
            return null;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) {
            return null;
        } finally {
            Decoder.Release();
        }
    }

    private static bool Unchanged(FileInfo file) {
        var current = new FileInfo(file.FullName);
        return current.Exists && current.Length == file.Length && current.LastWriteTimeUtc == file.LastWriteTimeUtc
            && !current.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }
}

public sealed partial class EpisodeSceneCheck {
    internal async Task<EpisodeEvidence?> SamplesAsync(string original, string candidate, EpisodeMediaReview review, CancellationToken token) {
        var folder = Directory.CreateTempSubdirectory();
        try {
            var probe = new MediaProbeService(processes, tools);
            var left = await probe.ProbeVideoAsync(original, token);
            var right = await probe.ProbeVideoAsync(candidate, token);
            if (!Usable(left) || !Usable(right)) return null;
            var frames = new List<EpisodeSample>();
            var clips = new List<EpisodeSample>();
            foreach (var check in review.Checks.Where(item => item.Seconds >= 0 && item.Label is SceneLabel or SoundtrackLabel).Take(8)) {
                var seconds = check.Seconds!.Value;
                var audio = check.Label == SoundtrackLabel;
                var first = await Decode(original, left!, seconds, audio);
                var second = await Decode(candidate, right!, seconds, audio);
                if (first != null && second != null)
                    (audio ? clips : frames).Add(new(seconds, check.Detail, first, second));
            }
            return frames.Count + clips.Count == 0 ? null : new(frames, clips);
        } finally {
            folder.Delete(true);
        }

        async Task<string?> Decode(string path, VideoProbeResult info, double seconds, bool audio) {
            var output = Path.Combine(folder.FullName, audio ? "clip.wav" : "frame.jpg");
            var track = info.Streams?.Where(stream => stream.Type == StreamKind.Audio.ToCode())
                .OrderByDescending(stream => stream.IsDefault).FirstOrDefault();
            if (audio && track == null) return null;
            // Honor display aspect even on anamorphic encodes. Square pixels keep the browser comparison accurate.
            var aspect = Aspect(info);
            if (aspect is < .25 or > 5) return null;
            var width = (int)Math.Min(1280, 900 * aspect);
            var height = (int)Math.Round(width / aspect);
            string[] options = audio
                ? ["-map", $"0:{track!.StreamIndex}", "-t", "12", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le"]
                : ["-map", "0:V:0", "-frames:v", "1", "-vf", $"scale={width}:{height}:flags=bicubic,setsar=1", "-q:v", "2"];
            File.Delete(output);
            var result = await processes.RunAsync(tools.FfmpegPath, ["-nostdin", "-v", "error", "-threads", "1",
                "-ss", seconds.ToString("F3", CultureInfo.InvariantCulture), "-i", path, "-map_metadata", "-1",
                "-filter_threads", "1", .. options, "-threads", "1", output], null, token, lowPriority: true);
            if (result.ExitCode != 0 || new FileInfo(output) is not { Exists: true, Length: > 128 and < 1200000 }) return null;
            return Convert.ToBase64String(await File.ReadAllBytesAsync(output, token));
        }
    }
}
