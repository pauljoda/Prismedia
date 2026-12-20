using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

internal sealed partial class EfMetadataMonitor {
    private sealed record FrameReceipt(string? Stamp, MetadataFrameCheck Check);
    private static FrameReceipt? ReceiptFor(MetadataReviewRow row) => row.FrameCheckJson == null
        ? null : JsonSerializer.Deserialize<FrameReceipt>(row.FrameCheckJson);

    private async Task<bool> SameVideoAsync(MetadataReviewRow row, bool adult, CancellationToken token) =>
        ReceiptFor(row)?.Stamp is not { } stamp || sampler != null &&
        (await sampler.SourceAsync(row.EntityId, adult, token))?.Stamp == stamp;

    private async Task<MetadataFrame[]> InspectVideoAsync(MetadataLease lease, EntityRow entity, MetadataReviewRow review,
        CancellationToken token) {
        if (!lease.Coverage.Frames || sampler == null ||
            EntityKindRegistry.All.Single(k => k.Code == entity.KindCode) is not IPlayableVideoKindDefinition) return [];
        AssistantModelProfile? sent = null;
        MetadataFrame[] Record(string status, string? stamp = null, MetadataFrame[]? frames = null) {
            review.FrameCheckJson = JsonSerializer.Serialize(new FrameReceipt(stamp,
                new(status, sent?.ProviderName, sent?.Model, frames ?? [])));
            return frames ?? [];
        }

        try {
            if (await models.ResolveAsync(AssistantModelRole.Vision, token) is not { } initial ||
                !FrameIdentification.Allowed(initial.Profile)) return Record("Vision unavailable or missing frame permission.");
            if (!await Current(lease).AnyAsync(r => r.Day == null || r.Day != Today || r.Calls < DailyLimit, token)) {
                review.RetryAt = Today.AddDays(1);
                return Record("Frame check deferred at the daily limit.");
            }
            var source = await sampler.SourceAsync(entity.Id, lease.IncludeNsfw, token);
            if (source == null) return Record("No single, verified local video source.");
            var samples = await sampler.SampleAsync(source, token);
            if (samples.Length == 0) return Record("No usable frames decoded.");
            var model = await models.ResolveAsync(AssistantModelRole.Vision, token);
            if (model == null || !FrameIdentification.Allowed(model.Profile) || model.Profile.ProviderId != initial.Profile.ProviderId
                || model.Profile.Model != initial.Profile.Model || !await Gaps(lease).AnyAsync(e => e.Id == entity.Id && e.UpdatedAt == entity.UpdatedAt, token)
                || await sampler.SourceAsync(entity.Id, lease.IncludeNsfw, token) != source)
                return Record("Source or permissions changed before sharing.");
            if (!await ReserveCallAsync(lease, Today, token)) return Record("No frame check allowance left.");
            sent = model.Profile;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(35));
            var frames = await FrameIdentification.ReadAsync(model, samples, timeout.Token);
            return frames == null ? Record("Vision returned incomplete or invalid evidence.") :
                Record("Checked opening, scene and credit samples where available.", source.Stamp, frames);
        } catch (Exception) when (!token.IsCancellationRequested) {
            return Record(sent == null ? "Could not prepare video frames." : "Vision could not complete the frame check.");
        }
    }
}
