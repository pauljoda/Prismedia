using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Prismedia.Application.Videos;

namespace Prismedia.Infrastructure.Videos;

/// <summary>
/// Serves a deep resume or seek without waiting for the linear stream copy to reach it.
/// </summary>
/// <remarks>
/// The linear copy starts at the beginning and needs about a second per minute of video, so resuming an
/// hour in used to wait a minute. A jump is a second, short copy that starts at the requested segment.
/// ffmpeg's own six-second cuts depend on where a copy starts, so a jump is cut at EVERY keyframe
/// instead and the pieces between two playlist boundaries are joined. The result carries the same
/// packets and timestamps as the linear copy's segment, which later replaces it.
/// </remarks>
public sealed partial class HlsAssetService {
    // Closer than this, the linear copy arrives about as fast as a jump would.
    private const double RemuxJumpThresholdSeconds = RemuxReadRate * 2;
    private static readonly TimeSpan RemuxJumpPollInterval = TimeSpan.FromMilliseconds(25);
    private static readonly ConcurrentDictionary<string, RemuxJump> RemuxJumps = new();

    /// <summary>One bounded copy covering <paramref name="First"/> up to, not including, <paramref name="End"/>.</summary>
    private sealed record RemuxJump(int First, int End, Task Task, CancellationTokenSource Cancellation);

    /// <summary>One playlist segment as a run of source keyframes.</summary>
    /// <param name="FirstKeyframe">Index of the keyframe the segment starts at.</param>
    /// <param name="EndKeyframe">Index of the keyframe the next segment starts at, or the keyframe count.</param>
    internal readonly record struct RemuxSegmentRun(int FirstKeyframe, int EndKeyframe);

    /// <summary>
    /// Groups keyframes into the segments of the VOD playlist, using the same rolling threshold as
    /// <see cref="BuildRemuxSegmentDurations(IReadOnlyList{RemuxKeyframe}, double)"/>.
    /// </summary>
    internal static IReadOnlyList<RemuxSegmentRun> BuildRemuxSegmentRuns(IReadOnlyList<RemuxKeyframe> keyframes) {
        var runs = new List<RemuxSegmentRun>();
        var first = 0;
        var target = keyframes[0].KeyframePts + SegmentDurationSeconds;
        for (var index = 0; index < keyframes.Count; index++) {
            if (keyframes[index].KeyframePts < target) {
                continue;
            }

            runs.Add(new RemuxSegmentRun(first, index));
            first = index;
            target += SegmentDurationSeconds;
        }

        runs.Add(new RemuxSegmentRun(first, keyframes.Count));
        return runs;
    }

    /// <summary>Starts a jump when a requested segment is far ahead of everything being copied.</summary>
    private async Task EnsureRemuxJumpAsync(
        Guid id,
        VideoSourceFile source,
        string key,
        int? audioStreamIndex,
        bool copyAudio,
        string remuxDir,
        string fileName,
        HlsAssetServiceOptions options,
        CancellationToken cancellationToken) {
        if (File.Exists(Path.Combine(remuxDir, fileName)) ||
            !int.TryParse(Path.GetFileNameWithoutExtension(fileName).AsSpan("seg_".Length), out var segment) ||
            !RemuxGenerations.TryGetValue(key, out var linear) ||
            linear.Task.IsCompleted ||
            TryReadDurableKeyframes(id, source) is not { Count: > 1 } keyframes) {
            return;
        }

        var runs = BuildRemuxSegmentRuns(keyframes);
        if (segment >= runs.Count || !IsFar(await LinearFrontierAsync(remuxDir, cancellationToken))) {
            return;
        }

        var startLock = RemuxStartLocks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await startLock.WaitAsync(cancellationToken);
        try {
            if (RemuxJumps.TryGetValue(key, out var current)) {
                if (!current.Task.IsCompleted && segment >= current.First && segment < current.End) {
                    return;
                }

                current.Cancellation.Cancel();
            }

            // Long enough for the linear copy to pass this point while the viewer watches.
            var start = StartOf(segment);
            var until = start + RemuxJumpThresholdSeconds + 2 * start / RemuxReadRate;
            var end = segment + 1;
            while (end < runs.Count && StartOf(end) < until) {
                end++;
            }

            // Stopping or reaping the linear copy stops its jump as well.
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(linear.Cancellation.Token);
            RemuxJumps[key] = new RemuxJump(
                segment,
                end,
                Task.Run(
                    () => RunRemuxJumpAsync(
                        id, source, audioStreamIndex, copyAudio, remuxDir, keyframes, runs, segment, end, options, cancellation.Token),
                    CancellationToken.None),
                cancellation);
        } finally {
            startLock.Release();
        }

        double StartOf(int index) => keyframes[runs[index].FirstKeyframe].KeyframePts;
        bool IsFar(int frontier) =>
            segment > frontier && StartOf(segment) - StartOf(Math.Min(frontier, runs.Count - 1)) > RemuxJumpThresholdSeconds;
    }

    /// <summary>Returns how many segments the linear copy has finished.</summary>
    private static async Task<int> LinearFrontierAsync(string remuxDir, CancellationToken cancellationToken) {
        var playlist = Path.Combine(remuxDir, "index.m3u8");
        return File.Exists(playlist)
            ? (await File.ReadAllLinesAsync(playlist, cancellationToken)).Count(line => line.StartsWith("seg_", StringComparison.Ordinal))
            : 0;
    }

    private async Task RunRemuxJumpAsync(
        Guid id,
        VideoSourceFile source,
        int? audioStreamIndex,
        bool copyAudio,
        string remuxDir,
        IReadOnlyList<RemuxKeyframe> keyframes,
        IReadOnlyList<RemuxSegmentRun> runs,
        int first,
        int end,
        HlsAssetServiceOptions options,
        CancellationToken cancellationToken) {
        var directory = Path.Combine(remuxDir, $"jump_{Guid.NewGuid():N}");
        using var copyLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<Processes.ProcessExecutionResult>? copy = null;
        try {
            Directory.CreateDirectory(directory);
            var origin = await ProbeTimeAsync(options, ["-show_entries", "format=start_time", source.Path], cancellationToken) ?? 0;
            var start = keyframes[runs[first].FirstKeyframe].KeyframePts - origin;
            double? stop = end < runs.Count ? keyframes[runs[end].FirstKeyframe].KeyframePts - origin + 1 : null;
            copy = _processes!.RunAsync(
                options.FfmpegPath,
                RemuxJumpArguments(source, audioStreamIndex, copyAudio, directory, start, stop),
                environment: null,
                copyLifetime.Token);

            // ffmpeg may begin at an earlier keyframe than asked, so read where the copy really starts.
            if (!await WaitForPieceAsync(0)) {
                await ReportFailureAsync();
                return;
            }

            var opened = await ProbeTimeAsync(
                options,
                [
                    "-select_streams", "v:0", "-show_entries", "packet=pts_time", "-read_intervals", "%+#1",
                    $"concat:{Path.Combine(directory, "init.mp4")}|{PiecePath(0)}",
                ],
                cancellationToken);
            var offset = opened is { } time ? IndexOfKeyframe(keyframes, time + origin) : -1;
            if (offset < 0 || offset > runs[first].FirstKeyframe) {
                _logger?.LogWarning("Resume copy for {VideoId} started at an unknown keyframe; waiting for the full copy.", id);
                return;
            }

            for (var segment = first; segment < end; segment++) {
                var run = runs[segment];
                if (!await WaitForPieceAsync(run.EndKeyframe - 1 - offset)) {
                    await ReportFailureAsync();
                    return;
                }

                await PublishAsync(segment, run.FirstKeyframe - offset, run.EndKeyframe - offset);
            }
        } catch (OperationCanceledException) {
            // The viewer left or sought elsewhere.
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "Resume copy failed for {VideoId}; waiting for the full copy.", id);
        } finally {
            copyLifetime.Cancel();
            if (copy is not null) {
                await Task.WhenAny(copy);
                _ = copy.Exception;
            }

            try {
                Directory.Delete(directory, recursive: true);
            } catch (IOException) {
                // The cache sweep removes it with the rest of this video's copy.
            }
        }

        string PiecePath(int index) => Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"piece_{index:00000}.m4s"));

        // A piece appears under its final name only once complete. ffmpeg writes the last one as it exits.
        async Task<bool> WaitForPieceAsync(int index) {
            while (!File.Exists(PiecePath(index))) {
                if (copy!.IsCompleted) {
                    return File.Exists(PiecePath(index));
                }

                await Task.Delay(RemuxJumpPollInterval, cancellationToken);
            }

            return true;
        }

        async Task PublishAsync(int segment, int from, int to) {
            var target = Path.Combine(remuxDir, string.Create(CultureInfo.InvariantCulture, $"seg_{segment:00000}.m4s"));
            var joined = Path.Combine(directory, "joined.m4s");
            if (!File.Exists(target)) {
                await using (var output = File.Create(joined)) {
                    for (var index = from; index < to; index++) {
                        await using var piece = File.OpenRead(PiecePath(index));
                        await piece.CopyToAsync(output, cancellationToken);
                    }
                }

                File.Move(joined, target, overwrite: true);
            }

            for (var index = from; index < to; index++) {
                File.Delete(PiecePath(index));
            }
        }

        async Task ReportFailureAsync() =>
            _logger?.LogWarning(
                "Resume copy for {VideoId} ended early; waiting for the full copy: {Error}",
                id,
                (await copy!).StandardError);
    }

    private static int IndexOfKeyframe(IReadOnlyList<RemuxKeyframe> keyframes, double time) {
        for (var index = 0; index < keyframes.Count; index++) {
            // Container timestamps are rounded to a millisecond, far finer than any frame.
            if (Math.Abs(keyframes[index].KeyframePts - time) < 0.003) {
                return index;
            }
        }

        return -1;
    }

    private async Task<double?> ProbeTimeAsync(
        HlsAssetServiceOptions options,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken) {
        var result = await _processes!.RunAsync(
            options.FfprobePath,
            ["-v", "error", "-of", "csv=print_section=0", .. arguments],
            environment: null,
            cancellationToken);
        var value = result.StandardOutput.Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var time) ? time : null;
    }

    /// <summary>Builds a copy that starts near one keyframe and is cut at every keyframe after it.</summary>
    internal static IReadOnlyList<string> RemuxJumpArguments(
        VideoSourceFile source,
        int? audioStreamIndex,
        bool copyAudio,
        string directory,
        double startSeconds,
        double? stopSeconds) {
        static string Seconds(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
        // Encoded audio must fall on the same 1024-sample frames as the linear copy's.
        var audioStart = Math.Floor(startSeconds * TranscodedAudioSampleRate / 1024) * 1024 / TranscodedAudioSampleRate;
        List<string> arguments = [
            "-hide_banner", "-y", "-loglevel", "error", "-nostats", "-threads", "2",
            "-readrate_initial_burst", RemuxInitialBurstSeconds.ToString(CultureInfo.InvariantCulture),
            "-readrate", RemuxReadRate.ToString(CultureInfo.InvariantCulture),
            "-noaccurate_seek", "-ss", Seconds(startSeconds),
            "-copyts", "-start_at_zero",
            "-i", source.Path,
            "-map", "0:v:0",
            "-map", audioStreamIndex is null ? "0:a:0?" : $"0:{audioStreamIndex.Value}?",
            "-map_metadata", "-1", "-map_chapters", "-1",
            // Keep the leading pictures that decode after the first keyframe but present before it.
            "-copypriorss", "1",
            "-c:v", "copy",
            .. HevcSampleEntryTagArguments(source),
            .. RemuxAudioArguments(source, audioStreamIndex, copyAudio, audioStart),
        ];
        if (stopSeconds is { } stop) {
            arguments.AddRange(["-to", Seconds(stop)]);
        }

        arguments.AddRange([
            "-avoid_negative_ts", "disabled",
            "-f", "hls",
            "-hls_time", "0.001",
            "-hls_segment_type", "fmp4",
            // AC-3 cannot be described until its first packet, which can follow the first cut.
            "-hls_segment_options", "movflags=+frag_discont+delay_moov",
            "-hls_fmp4_init_filename", "init.mp4",
            "-hls_playlist_type", "event",
            "-hls_flags", "temp_file",
            "-hls_list_size", "0",
            "-hls_segment_filename", Path.Combine(directory, "piece_%05d.m4s"),
            Path.Combine(directory, "index.m3u8"),
        ]);
        return arguments;
    }
}
