using System.ComponentModel;
using System.Text;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Tools;

/// <summary>Scope for a local investigation. An explicit season zero limits the check to specials.</summary>
public sealed record InvestigateSeriesArgs(
    [property: Description("Series id from title search. Defaults to the current title's series.")] Guid? SeriesId = null,
    [property: Description("Optional season number. Use 0 for specials.")] int? SeasonNumber = null,
    [property: Description("Optional administrator quality preview at 720, 1080 or 2160. Uses local probe data only.")] int? UpgradeTargetHeight = null,
    [property: Description("Preview prompt-guided upgrades without a fixed quality target.")] bool Automatic = false);

/// <summary>Reports coverage and conflicts from local records, independent of a model's interpretation.</summary>
public sealed class InvestigateSeriesTool(IAssistantCatalogReader catalog, AssistantSeriesReview review,
    IAssistantSeriesReader reader, SeriesAssessmentService assessments) : AssistantTool<InvestigateSeriesArgs> {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.InvestigateSeries;
    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;
    /// <inheritdoc />
    protected override string Description => "Check a visible TV series or season for missing attachments, duplicate numbers, shared sources and conflicting records. Administrators also see acquisition, monitor and history checks. Returns a report number.";

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(InvestigateSeriesArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        if ((arguments.SeriesId ?? context.ContextEntityId) is not { } id || arguments.SeasonNumber < 0)
            return AssistantToolOutcome.Failed("Choose a series and optionally a non-negative season number.");
        var item = await catalog.GetAsync(id, context.HideNsfw, cancellationToken);
        if (item is null || item.SeriesId is null && item.Kind != EntityKind.VideoSeries.ToCode())
            return AssistantToolOutcome.Failed("No visible series for that title.");
        var seriesId = item.SeriesId ?? item.Id;
        var season = arguments.SeasonNumber ?? (item.Kind == EntityKind.VideoSeason.ToCode() ? item.SeasonNumber : null);
        if (item.Kind == EntityKind.VideoSeason.ToCode() && season is null)
            return AssistantToolOutcome.Failed("The season is unnumbered. Check the parent series.");
        if (arguments.UpgradeTargetHeight is not (null or 720 or 1080 or 2160))
            return AssistantToolOutcome.Failed("Use Automatic or choose 720p, 1080p or 2160p for a fixed target.");
        var snapshot = await reader.ReadAsync(seriesId, context.HideNsfw, context.Authority.IsAdmin, cancellationToken);
        if (snapshot is null) return AssistantToolOutcome.Failed("The series is unavailable.");
        var report = review.Evaluate(snapshot, new(seriesId, season), context.Authority.IsAdmin);
        context.SeriesReports.Add(report);
        var text = new StringBuilder($"Report {context.SeriesReports.Count} for {report.Title} (series id {seriesId})")
            .Append(season.HasValue ? $", season {season}" : ", all seasons")
            .Append($". Local episodes: {report.Total}. Source attached: {report.Attached}. Without source: {report.Total - report.Attached}. ")
            .Append(report.CheckedActivity ? $"Eligible to request: {report.Targets().Count}." : "Acquisitions and monitors were not checked.")
            .Append(" No disk, playback or external provider verification.");
        if ((arguments.UpgradeTargetHeight != null || arguments.Automatic) && context.Authority.IsAdmin) {
            var plan = new SeriesOptimizationRequest(false, false, arguments.UpgradeTargetHeight, null, null, null,
                Automatic: arguments.Automatic && arguments.UpgradeTargetHeight == null);
            var preview = await assessments.AssessAsync(snapshot, report, plan, cancellationToken);
            var goal = plan.TargetHeight is { } height ? $"{height}p" : "automatic";
            text.AppendLine().Append($"Local {goal} preview. {preview.Recommendation} Track tags are unverified. Low bitrate alone cannot establish quality.");
            foreach (var row in preview.Episodes.Where(row => !row.Episode.Missing && (row.NeedsReview || row.Episode.CanSearch))
                .OrderByDescending(row => row.CanIncludeLowBitrate).ThenByDescending(row => row.Episode.CanSearch).Take(16)) {
                var episode = row.Episode;
                text.AppendLine().Append($"S{episode.Season:00}E{episode.Episode:00} · {episode.Source} · {row.Measurements} · {string.Join(", ", episode.Reasons)}");
            }
        }
        foreach (var group in report.Findings.SelectMany(row => row.Notes).GroupBy(note => note).OrderByDescending(group => group.Count()).Take(20))
            text.AppendLine().Append(group.Key).Append(": ").Append(group.Count());
        foreach (var row in report.Findings.Take(32))
            text.AppendLine().Append($"S{row.Season:00}E{row.Episode:00} {row.Title[..Math.Min(row.Title.Length, 100)]} · {(row.Attached ? "attached" : "missing")} · {string.Join(", ", row.Notes)}");
        if (report.Findings.Count > 32) text.AppendLine().Append("First 32 findings shown here. Check a specific season for more detail.");
        return new AssistantToolOutcome(text.ToString(), Output(report), TitleIds: report.Findings.Count > 0
            ? report.Findings.Select(item => item.Id).ToArray() : [seriesId]);
    }
}

/// <summary>Refers only to a server-built report in this turn.</summary>
public sealed record RequestMissingEpisodesArgs(
    [property: Description("Report number returned by investigate_series this turn.")] int ReportNumber,
    [property: Description("Optional exact episode numbers within a single-season report. Omit for all eligible episodes.")] IReadOnlyList<int>? EpisodeNumbers = null);

/// <summary>Builds one approval card using only eligible episodes from the reviewed scope.</summary>
public sealed class RequestMissingEpisodesTool(IAssistantProposalStore proposals, TimeProvider clock) : AssistantTool<RequestMissingEpisodesArgs> {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.RequestMissingEpisodes;
    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.RequestContent;
    /// <inheritdoc />
    protected override bool AdminOnly => true;
    /// <inheritdoc />
    protected override string Description => "Propose requests for eligible missing episodes from a current series report. Requires explicit user intent and separate card approval. Never starts a download itself.";

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(RequestMissingEpisodesArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        if (arguments.ReportNumber < 1 || arguments.ReportNumber > context.SeriesReports.Count)
            return AssistantToolOutcome.Failed("Check the series in this turn before proposing requests.");
        var report = context.SeriesReports[arguments.ReportNumber - 1];
        if (!report.CheckedActivity) return AssistantToolOutcome.Failed("Acquisition checks are required.");
        if (arguments.EpisodeNumbers is { } numbers) {
            if (report.Scope.SeasonNumber is null || numbers.Count == 0)
                return AssistantToolOutcome.Failed("Choose a single season and a non-empty list of episode numbers.");
            var selected = numbers.ToHashSet();
            report = report with { Findings = report.Findings.Where(item => item.Eligible && item.Episode is { } number && selected.Contains(number)).ToArray() };
            if (report.Findings.Count != selected.Count) return AssistantToolOutcome.Failed("Some selected episodes are unavailable or excluded. No card was created.");
        }
        var targets = report.Targets();
        if (targets.Count == 0) return AssistantToolOutcome.Failed("No eligible episodes in that report.");
        if (targets.Count > 50) return AssistantToolOutcome.Failed("More than 50 episodes. Narrow the request to one season or specific episodes.");
        if (context.Proposals.Any(card => card.Action == AssistantActionKind.Request.ToCode() && card.Targets.Any(target => targets.Any(item => item.EntityId == target.EntityId))))
            return AssistantToolOutcome.Failed("A request card in this reply already includes some of those episodes.");
        var summary = $"Request {targets.Count} missing {(targets.Count == 1 ? "episode" : "episodes")} of “{report.Title}”";
        var proposal = new AssistantProposal(Guid.CreateVersion7(clock.GetUtcNow()), context.RunId, context.UserId, AssistantActionKind.Request,
            summary, targets, new AssistantProposalValues(Series: report.Scope), AssistantProposalStatus.Pending, null);
        await proposals.AddAsync(proposal, cancellationToken);
        context.Proposed(proposal.ToView());
        return new AssistantToolOutcome($"{summary}. Waiting for approval. Nothing has started.", Output(new { count = targets.Count }));
    }
}
