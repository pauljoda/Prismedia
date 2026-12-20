using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Plugins;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

internal sealed partial class EfMetadataMonitor {
    // Identity checks and Vision draw from the same allowance. A failed request still counts.
    private async Task<bool> ReserveCallAsync(MetadataLease lease, DateTimeOffset today, CancellationToken token) =>
        await Current(lease).Where(r => r.Day == null || r.Day != today || r.Calls < DailyLimit)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.Calls, r => r.Day == today ? r.Calls + 1 : 1)
                .SetProperty(r => r.Day, today), token) == 1;

    private async Task AssessArtworkAsync(MetadataLease lease, MetadataFacts facts, EntityMetadataProposal proposal,
        FillPlan plan, PreparedImage[] images, CancellationToken token) {
        ArtworkVerdict[]? results = null;
        string status = "Vision unavailable or missing artwork permission.";
        var candidate = Candidate(proposal);
        var target = new ArtworkTarget(Value(facts.Title, 200) ?? "", facts.Aliases.Select(t => Value(t, 200)).OfType<string>().ToArray(),
            Value(facts.Series ?? facts.Parent, 200), facts.Year ?? candidate.Year, facts.Season, facts.Episode);
        try {
            var vision = await models.ResolveAsync(AssistantModelRole.Vision, token);
            if (vision != null && ArtworkAssessment.Allowed(vision.Profile)) {
                var samples = images.Select(i => i.Resize(512)).OfType<byte[]>().ToArray();
                if (samples.Length != images.Length) status = "Could not prepare thumbnails.";
                else if (!await ReserveCallAsync(lease, Today, token)) status = "Vision skipped at the daily limit.";
                else {
                    status = $"Vision requested from {vision.Profile.ProviderName} · {vision.Profile.Model} with {samples.Length} {(samples.Length == 1 ? "thumbnail" : "thumbnails")}.";
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(40));
                    results = await ArtworkAssessment.InspectAsync(vision, target, samples, timeout.Token);
                    if (results == null) status += " No usable assessment.";
                }
            }
        } catch (Exception) when (!token.IsCancellationRequested) {
            status += " Could not complete the check.";
        }
        token.ThrowIfCancellationRequested();

        // Rank remains local. Reject even the top-ranked image when the visual evidence disagrees.
        if (results != null) {
            for (var i = 0; i < images.Length; i++) {
                if (images[i].Padded) results[i] = new(false, results[i].Evidence + ", wide borders detected locally");
            }
        }
        var winner = results == null ? -1 : Array.FindIndex(results, verdict => verdict.Suitable);
        if (winner >= 0) {
            plan.Image = images[winner];
            var explanation = $"Selected {images[winner].Width} × {images[winner].Height} by fit, resolution and contrast. {results![winner].Evidence}";
            if (winner > 0) explanation += ". Skipped higher-ranked artwork. " + string.Join(" / ", results.Take(winner).Select(v => v.Evidence));
            plan.ArtworkEvidence = $"{status} {explanation}.";
            return;
        }

        plan.ArtworkEvidence = $"{status} Check artwork before adding it.";
        if (candidate.ExternalIds.Count > 12 || candidate.ExternalIds.Any(pair => Value(pair.Key, 64) == null || Value(pair.Value, 200) == null)
            || candidate.ExternalIds.Count == 0 && Value(candidate.Title, 300) == null) {
            plan.ArtworkEvidence += " No stable plugin match. Use Identify.";
            return;
        }
        plan.ArtworkOptions = images.Select((image, index) => {
            var label = image.Role == EntityFileRole.Poster ? "Poster" : "Cover";
            var evidence = results?[index].Evidence ?? (image.Padded ? "Wide borders detected locally" : "Visual match unverified");
            var thumbnail = image.Resize(160);
            return new StoredOption(new(Guid.NewGuid(), $"{label} · {image.Width} × {image.Height}", candidate.Year, null, evidence,
                false, thumbnail == null ? null : Convert.ToBase64String(thumbnail)), new(candidate.ExternalIds), null, image.Hash);
        }).ToArray();
    }

    // Artwork may still need a decision after we safely added other fields. Give it a separate receipt
    // at the same catalog version so confirming or undoing the image cannot overwrite the earlier receipt.
    private void RecordArtworkReview(MetadataReviewRow review, FillPlan plan) {
        if (plan.ArtworkEvidence == null) return;
        var target = review;
        if (plan.ArtworkOptions != null && (review.Description != null || review.Classification != null || review.AdditionsJson != null)) {
            target = new() { Id = Guid.NewGuid(), EntityId = review.EntityId, Version = review.Version, At = review.At,
                Coverage = review.Coverage, Provider = review.Provider, Match = review.Match };
            db.MetadataReviews.Add(target);
        }
        target.Reason = (target.Reason + " " + plan.ArtworkEvidence).Trim();
        if (plan.ArtworkOptions != null) target.OptionsJson = JsonSerializer.Serialize(plan.ArtworkOptions);
    }
}
