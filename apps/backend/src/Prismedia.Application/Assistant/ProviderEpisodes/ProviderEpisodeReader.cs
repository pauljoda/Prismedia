using Microsoft.Extensions.Logging;
using Prismedia.Application.Entities;
using Prismedia.Application.Plugins;
using Prismedia.Application.Requests;
using Prismedia.Contracts.Plugins;
using Prismedia.Contracts.Requests;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.ProviderEpisodes;

/// <summary>One episode as a metadata provider lists it.</summary>
/// <param name="SeasonNumber">Provider season number.</param>
/// <param name="EpisodeNumber">Provider episode number.</param>
/// <param name="Title">Provider title.</param>
/// <param name="Overview">Provider overview, if any.</param>
/// <param name="AirDate">Air date text, if any.</param>
public sealed record ProviderEpisode(int SeasonNumber, int EpisodeNumber, string Title, string? Overview, string? AirDate);

/// <summary>A provider season and the episodes read for it.</summary>
/// <param name="Number">Season number.</param>
/// <param name="Identity">The season's provider identity, which the request review flow can open.</param>
/// <param name="Episodes">Episodes in number order.</param>
public sealed record ProviderSeason(int Number, ExternalIdentity Identity, IReadOnlyList<ProviderEpisode> Episodes);

/// <summary>What a provider returned for a series within the lookup budget.</summary>
/// <param name="PluginId">Plugin that answered.</param>
/// <param name="Seasons">Seasons read, with episodes.</param>
/// <param name="Unread">Season numbers the provider lists that were not read.</param>
public sealed record ProviderSeriesEpisodes(string PluginId, IReadOnlyList<ProviderSeason> Seasons, IReadOnlyList<int> Unread);

/// <summary>Reads a local series' episode list from its metadata provider without changing the library.</summary>
public interface IProviderEpisodeReader {
    /// <summary>
    /// Reads up to <paramref name="maxSeasons"/> seasons, choosing them by <paramref name="priority"/> (lower first;
    /// <see cref="int.MaxValue"/> skips a season).
    /// Returns null when the series has no provider identity or no plugin answers.
    /// </summary>
    Task<ProviderSeriesEpisodes?> ReadAsync(Guid seriesId, Func<int, int> priority, int maxSeasons, bool hideNsfw,
        CancellationToken cancellationToken);
}

/// <summary>Reads provider episode lists through the request review source, the same read-only path Request uses.</summary>
public sealed class PluginProviderEpisodeReader(
    IEntityExternalIdentityStore identities, IPluginIdentityRouter router, IPluginRequestProgressiveReviewSource reviews,
    ILogger<PluginProviderEpisodeReader> logger) : IProviderEpisodeReader {
    private const int MaximumRoutes = 2;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    /// <inheritdoc />
    public async Task<ProviderSeriesEpisodes?> ReadAsync(Guid seriesId, Func<int, int> priority, int maxSeasons, bool hideNsfw,
        CancellationToken cancellationToken) {
        var attached = (await identities.ListAsync(seriesId, cancellationToken)).Select(item => item.Identity).Distinct().ToArray();
        if (attached.Length == 0) return null;
        var routes = await router.ResolveAsync(EntityKind.VideoSeries.ToCode(), IdentifyAction.LookupId, attached, cancellationToken);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(Budget);
        foreach (var route in routes.Take(MaximumRoutes)) {
            try {
                if (await ReadRouteAsync(route, priority, maxSeasons, hideNsfw, budget.Token) is { } result) return result;
            } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
                logger.LogDebug("Provider episode lookup exceeded its time budget.");
                break;
            } catch (Exception exception) when (exception is not OperationCanceledException) {
                logger.LogWarning(exception, "Could not read provider episodes from plugin {PluginId}.", route.PluginId);
            }
        }
        return null;
    }

    private async Task<ProviderSeriesEpisodes?> ReadRouteAsync(PluginIdentityRoute route, Func<int, int> priority, int maxSeasons,
        bool hideNsfw, CancellationToken cancellationToken) {
        var request = new RequestReviewRequest(RequestMediaKind.Series, route.PluginId, route.Identity);
        var series = await reviews.StartReviewAsync(request, hideNsfw, cancellationToken);
        if (series is null || series.Proposal.TargetKind != EntityKind.VideoSeries) return null;
        var seasons = series.Proposal.Children.Where(child => child.TargetKind == EntityKind.VideoSeason)
            .Select(child => (Proposal: child, Number: RequestProposalReading.SeasonNumberOf(child.Patch), Identity: IdentityFor(series, child)))
            .Where(item => item.Number is >= 0 && item.Identity is not null)
            .GroupBy(item => item.Number).Where(group => group.Count() == 1).Select(group => group.Single())
            .OrderBy(item => priority(item.Number!.Value)).ThenBy(item => item.Number)
            .ToArray();
        var read = new List<ProviderSeason>();
        var unread = new List<int>();
        foreach (var season in seasons) {
            var number = season.Number!.Value;
            if (read.Count >= maxSeasons || priority(number) == int.MaxValue || cancellationToken.IsCancellationRequested) {
                unread.Add(number);
                continue;
            }
            var episodes = Episodes(season.Proposal, number);
            if (episodes.Count == 0) {
                var seasonReview = await reviews.StartReviewAsync(
                    new RequestReviewRequest(RequestMediaKind.Season, route.PluginId, season.Identity!), hideNsfw, cancellationToken);
                if (seasonReview is not null && seasonReview.Proposal.TargetKind == EntityKind.VideoSeason) {
                    episodes = Episodes(seasonReview.Proposal, number);
                }
            }
            read.Add(new ProviderSeason(number, season.Identity!, episodes));
        }
        return new ProviderSeriesEpisodes(route.PluginId, read, unread.Order().ToArray());
    }

    private static IReadOnlyList<ProviderEpisode> Episodes(EntityMetadataProposal season, int seasonNumber) =>
        season.Children.Where(child => child.TargetKind == EntityKind.VideoEpisode && !string.IsNullOrWhiteSpace(child.Patch.Title)
                && (RequestProposalReading.SeasonNumberOf(child.Patch) is not { } parent || parent == seasonNumber))
            .Select(child => (child.Patch, Number: RequestProposalReading.EpisodeNumberOf(child.Patch)))
            .Where(item => item.Number is > 0)
            .GroupBy(item => item.Number).Where(group => group.Count() == 1).Select(group => group.Single())
            .OrderBy(item => item.Number)
            .Select(item => new ProviderEpisode(seasonNumber, item.Number!.Value, item.Patch.Title!.Trim(),
                string.IsNullOrWhiteSpace(item.Patch.Description) ? null : item.Patch.Description.Trim(),
                item.Patch.DateEntries.FirstOrDefault()?.Value ?? item.Patch.Dates.Values.FirstOrDefault()))
            .ToArray();

    private static ExternalIdentity? IdentityFor(RequestReviewResponse review, EntityMetadataProposal proposal) {
        var matches = review.Targets.Where(target => target.ProposalId == proposal.ProposalId && target.EntityKind == proposal.TargetKind).ToArray();
        return matches.Length == 1 ? matches[0].ExternalIdentity : null;
    }
}
