using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

public sealed partial class TvCatalogRepair {
    /// <summary>Identifies one repaired episode file whose rename left a redundant technical probe.</summary>
    public sealed record ProbeRequest(Guid SeriesId, Guid FileId, string Sha256);

    /// <summary>Records which probe IDs can be consolidated without losing technical data.</summary>
    public sealed record ProbeResult(string? Confirmation, Guid? Retain, Guid? Redundant, string? Blocker = null);

    /// <summary>Consolidates two equivalent probes after verifying the file and its current catalog owner.</summary>
    public async Task<ProbeResult> ReconcileProbeAsync(ProbeRequest request, string? confirmation, CancellationToken token) {
        if (confirmation is null) return (await ReadProbePlanAsync(request, token)).Result;

        var ids = await new EfEntityHierarchyReader(db).ListSubtreeIdsAsync(request.SeriesId, token);
        if (ids.Count == 0) return ProbeBlock("The series no longer exists.").Result;
        var result = ProbeBlock("A catalog lifecycle operation is already in progress.").Result;
        await lifecycle.ExecuteManyAsync(ids, async leaseToken => {
            if (db.Database.IsNpgsql()) {
                await db.Database.ExecuteSqlRawAsync("LOCK TABLE job_runs IN SHARE MODE NOWAIT", leaseToken);
            }
            var plan = await ReadProbePlanAsync(request, leaseToken);
            result = plan.Result;
            if (result.Blocker is not null) return;
            if (result.Confirmation != confirmation) {
                result = ProbeBlock("The probe changed since preview. Review a fresh preview.").Result;
                return;
            }

            // Retain the original technical IDs. The fresh probe has identical stream and video
            // metadata and is redundant after moving the original row to the current path.
            var fresh = await db.MediaSources.SingleAsync(row => row.Id == result.Redundant, leaseToken);
            var original = await db.MediaSources.SingleAsync(row => row.Id == result.Retain, leaseToken);
            var fingerprints = await db.EntityFileFingerprints.Where(row => row.EntityFileId == request.FileId)
                .ToArrayAsync(leaseToken);
            db.EntityFileFingerprints.RemoveRange(fingerprints.Where(row => plan.DuplicateFingerprints.Contains(row.Id)));
            db.MediaSources.Remove(fresh);
            await db.SaveChangesAsync(leaseToken);
            original.Path = fresh.Path;
            original.Name = fresh.Name;
            original.UpdatedAt = DateTimeOffset.UtcNow;
            foreach (var stream in await db.MediaStreams.Where(row => row.MediaSourceId == original.Id).ToArrayAsync(leaseToken)) {
                stream.EntityId = original.EntityId;
            }
            foreach (var fingerprint in fingerprints.Where(row => !plan.DuplicateFingerprints.Contains(row.Id))) {
                fingerprint.EntityId = original.EntityId;
            }
            await db.SaveChangesAsync(leaseToken);
        }, token);
        return result;
    }

    private async Task<ProbePlan> ReadProbePlanAsync(ProbeRequest request, CancellationToken token) {
        var file = await db.EntityFiles.AsNoTracking().SingleOrDefaultAsync(row => row.Id == request.FileId
            && row.Role == EntityFileRole.Source, token);
        if (file is null) return ProbeBlock("The episode source file no longer exists.");
        var ids = (await new EfEntityHierarchyReader(db).ListSubtreeIdsAsync(request.SeriesId, token)).ToArray();
        var episodeKind = EntityKind.VideoEpisode.ToCode();
        if (!ids.Contains(file.EntityId) || !await db.Entities.AnyAsync(row => row.Id == file.EntityId
            && row.KindCode == episodeKind && !row.IsLibraryArchived, token)) {
            return ProbeBlock("The file must belong to a visible episode in the specified series.");
        }
        var sources = await db.MediaSources.AsNoTracking().Where(row => row.EntityFileId == file.Id)
            .OrderBy(row => row.CreatedAt).ThenBy(row => row.Id).ToArrayAsync(token);
        if (sources.Length != 2 || sources.Any(row => row.EntityId != file.EntityId)
            || sources[0].Path == file.Path || sources[1].Path != file.Path || File.Exists(sources[0].Path)
            || Path.GetDirectoryName(sources[0].Path) != Path.GetDirectoryName(file.Path)
            || TechnicalSource(sources[0]) != TechnicalSource(sources[1])) {
            return ProbeBlock("The original and fresh probes are not equivalent records of the renamed file.");
        }
        var sourceIds = sources.Select(row => row.Id).ToArray();
        var streams = await db.MediaStreams.AsNoTracking().Where(row => sourceIds.Contains(row.MediaSourceId))
            .OrderBy(row => row.StreamIndex).ToArrayAsync(token);
        if (!streams.Where(row => row.MediaSourceId == sources[0].Id).Select(TechnicalStream)
            .SequenceEqual(streams.Where(row => row.MediaSourceId == sources[1].Id).Select(TechnicalStream))) {
            return ProbeBlock("The probes contain different stream metadata.");
        }

        var fingerprints = await db.EntityFileFingerprints.AsNoTracking().Where(row => row.EntityFileId == file.Id)
            .OrderBy(row => row.CreatedAt).ThenBy(row => row.Id).ToArrayAsync(token);
        var duplicateFingerprints = new List<Guid>();
        foreach (var group in fingerprints.GroupBy(row => row.Algorithm)) {
            if (group.Select(row => row.Value).Distinct(StringComparer.Ordinal).Skip(1).Any()) {
                return ProbeBlock("The probes have different file fingerprints.");
            }
            duplicateFingerprints.AddRange(group.Skip(1).Select(row => row.Id));
        }
        if (!await HasReviewedBytesAsync(file.Path, file.SizeBytes, request.Sha256, token)) {
            return ProbeBlock("The episode bytes no longer match the reviewed checksum.");
        }
        if (await ReadOperationBlockerAsync(request.SeriesId, [file.EntityId], [], null, token) is { } blocker) {
            return ProbeBlock(blocker);
        }
        var confirmation = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { request, file, sources, streams, fingerprints })));
        return new(new(confirmation, sources[0].Id, sources[1].Id), duplicateFingerprints.ToArray());
    }

    private static string TechnicalSource(MediaSourceRow source) => JsonSerializer.Serialize(new {
        source.Protocol, source.Container, source.SizeBytes, source.DurationSeconds, source.BitRate,
        source.VideoCodec, source.AudioCodec, source.Width, source.Height, source.FrameRate
    });

    private static string TechnicalStream(MediaStreamRow stream) => JsonSerializer.Serialize(new {
        stream.StreamIndex, stream.Type, stream.Codec, stream.Language, stream.Title, stream.Width, stream.Height,
        stream.FrameRate, stream.BitRate, stream.SampleRate, stream.Channels, stream.PixelFormat, stream.BitDepth,
        stream.ColorRange, stream.ColorSpace, stream.ColorTransfer, stream.ColorPrimaries, stream.DvProfile,
        stream.DvLevel, stream.RpuPresentFlag, stream.ElPresentFlag, stream.BlPresentFlag,
        stream.DvBlSignalCompatibilityId, stream.Hdr10PlusPresentFlag, stream.IsDefault, stream.IsForced
    });

    private static ProbePlan ProbeBlock(string reason) => new(new(null, null, null, reason), []);

    private sealed record ProbePlan(ProbeResult Result, Guid[] DuplicateFingerprints);
}
