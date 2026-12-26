using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Acquisition;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Processes;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Sample only the current, uniquely bound source selected by an approved series plan.</summary>
internal sealed class EpisodeDialogueProbe(PrismediaDbContext db, ProcessExecutor processes, MediaToolOptions tools) : IEpisodeDialogueProbe {
    public async Task<DialogueMeasurement?> MeasureAsync(Guid episodeId, CancellationToken token) {
        var source = await OwnedVideoEvidence.CurrentSources(db).AsNoTracking().Where(item => item.EntityId == episodeId)
            .Select(item => new { item.Path, item.SizeBytes, item.DurationSeconds, Track = db.MediaStreams
                .Where(track => track.MediaSourceId == item.Id && track.EntityId == episodeId && track.Type == StreamKind.Audio.ToCode())
                .OrderByDescending(track => track.IsDefault).ThenBy(track => track.StreamIndex)
                .Select(track => (int?)track.StreamIndex).FirstOrDefault() }).SingleOrDefaultAsync(token);
        if (source is not { DurationSeconds: double duration, Track: int index } || !EpisodeAudio.CanMeasure(duration)
            || !Path.IsPathFullyQualified(source.Path)) return null;

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromSeconds(45));
        DirectoryInfo? folder = null;
        try {
            var file = new FileInfo(source.Path);
            if (!file.Exists || file.Length != source.SizeBytes || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            folder = Directory.CreateTempSubdirectory();
            var audio = new EpisodeAudio(processes, tools, null);
            using var balance = new DialogueBalance();
            var scene = 0;
            foreach (var fraction in EpisodeAudio.BalanceSamples) {
                var clip = await audio.DecodeAsync(source.Path, index, duration * fraction, Path.Combine(folder.FullName, "audio.wav"), budget.Token);
                balance.Add(scene++, clip.Samples);
            }
            return balance.Measure();
        } catch (OperationCanceledException) when (!token.IsCancellationRequested) {
            return null;
        } catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) {
            return null;
        } finally {
            folder?.Delete(true);
        }
    }
}
