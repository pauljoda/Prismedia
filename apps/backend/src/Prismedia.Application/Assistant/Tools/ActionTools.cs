using System.ComponentModel;
using System.Globalization;
using System.Text;
using Prismedia.Application.Collections;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Tools;

/// <summary>Arguments shared by action tools that change a set of titles.</summary>
public sealed record TitleActionArgs(
    [property: Description("Ids of the titles to change, as returned by find_titles, get_entity, list_children or search_moments.")]
    IReadOnlyList<Guid> EntityIds,
    [property: Description("For mark_watched: true marks watched, false marks unwatched. For set_favorite: true adds, false removes. Defaults to true.")]
    bool? Value = null);

/// <summary>Arguments for <see cref="RateTitlesTool"/>.</summary>
public sealed record RateTitlesArgs(
    [property: Description("Ids of the titles to rate.")] IReadOnlyList<Guid> EntityIds,
    [property: Description("Stars from 1 to 5, or 0 to clear the rating.")] int Stars);

/// <summary>Arguments for <see cref="AddToCollectionTool"/>.</summary>
public sealed record AddToCollectionArgs(
    [property: Description("Ids of the titles to add.")] IReadOnlyList<Guid> EntityIds,
    [property: Description("Id of one of the person's collections from list_collections. Omit to create a new collection.")]
    Guid? CollectionId = null,
    [property: Description("Title for a new collection, when no collectionId is given.")]
    string? NewCollectionTitle = null);

/// <summary>Arguments for <see cref="ListCollectionsTool"/>.</summary>
public sealed record ListCollectionsArgs;

/// <summary>
/// Base for tools that turn a model request into a proposal card. They resolve every target
/// against what the person can see, persist the proposal, and change nothing.
/// </summary>
public abstract class ProposalTool<TArgs>(IAssistantCatalogReader catalog, IAssistantProposalStore proposals, TimeProvider clock)
    : AssistantTool<TArgs> where TArgs : class {
    /// <summary>Most titles one proposal may change.</summary>
    public const int MaxTargets = 200;

    /// <summary>Resolves ids to visible titles. Returns null with an error when any id is unknown.</summary>
    protected async Task<(IReadOnlyList<AssistantEntityFacts>? Titles, string? Error)> ResolveAsync(
        IReadOnlyList<Guid>? ids, AssistantToolContext context, CancellationToken cancellationToken) {
        if (ids is not { Count: > 0 }) return (null, "Give at least one title id.");
        var distinct = ids.Distinct().Take(MaxTargets + 1).ToArray();
        if (distinct.Length > MaxTargets) return (null, $"Choose at most {MaxTargets} titles. No partial card was created.");
        var found = new List<AssistantEntityFacts>();
        var missing = new List<Guid>();
        foreach (var id in distinct) {
            if (await catalog.GetAsync(id, context.HideNsfw, cancellationToken) is { } facts) {
                found.Add(facts);
            } else {
                missing.Add(id);
            }
        }
        return missing.Count > 0
            ? (null, $"No visible title has id {string.Join(", ", missing)}. Look titles up first and use the ids returned.")
            : (found, null);
    }

    /// <summary>Records a pending proposal and returns the observation for the model.</summary>
    protected async Task<AssistantToolOutcome> ProposeAsync(
        AssistantActionKind action,
        string summary,
        IReadOnlyList<AssistantEntityFacts> titles,
        AssistantProposalValues values,
        AssistantToolContext context,
        CancellationToken cancellationToken) {
        var proposal = new AssistantProposal(Guid.CreateVersion7(clock.GetUtcNow()), context.RunId, context.UserId, action, summary,
            titles.Select(Target).ToArray(), values, AssistantProposalStatus.Pending, null);
        await proposals.AddAsync(proposal, cancellationToken);
        var view = proposal.ToView();
        context.Proposed(view);
        return new AssistantToolOutcome(
            $"Proposal shown to the person for approval: {summary}. Nothing has changed yet; it applies only if they approve.",
            Output(view));
    }

    /// <summary>Plain list of titles for a summary line.</summary>
    protected static string Names(IReadOnlyList<AssistantEntityFacts> titles) => titles.Count switch {
        1 => Name(titles[0]),
        2 => $"{Name(titles[0])} and {Name(titles[1])}",
        _ => $"{titles.Count} titles"
    };

    private static string Name(AssistantEntityFacts facts) => $"“{facts.Title}”";

    private static AssistantProposalTarget Target(AssistantEntityFacts facts) {
        var detail = new StringBuilder();
        if (facts.SeriesTitle is { } series) detail.Append(series);
        if (facts.SeasonNumber is not null || facts.EpisodeNumber is not null) {
            if (detail.Length > 0) detail.Append(' ');
            detail.Append(CultureInfo.InvariantCulture,
                $"S{facts.SeasonNumber?.ToString("00", CultureInfo.InvariantCulture) ?? "?"}E{facts.EpisodeNumber?.ToString("00", CultureInfo.InvariantCulture) ?? "?"}");
        }
        return new AssistantProposalTarget(facts.Id, facts.Kind, facts.Title, detail.Length > 0 ? detail.ToString() : null);
    }
}

/// <summary>Proposes marking titles watched or unwatched. Series and seasons expand to their owned episodes.</summary>
public sealed class MarkWatchedTool(IAssistantCatalogReader catalog, IAssistantProposalStore proposals, TimeProvider clock)
    : ProposalTool<TitleActionArgs>(catalog, proposals, clock) {
    private readonly IAssistantCatalogReader _catalog = catalog;

    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.MarkWatched;

    /// <inheritdoc />
    protected override string Description =>
        "Propose marking titles watched (value true) or unwatched (value false) for the person. A series or season covers its episodes " +
        "in the library. Shows an approval card; nothing changes unless the person approves.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Personal;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(TitleActionArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var (titles, error) = await ResolveAsync(arguments.EntityIds, context, cancellationToken);
        if (titles is null) return AssistantToolOutcome.Failed(error!);
        var leaves = new List<AssistantEntityFacts>();
        foreach (var title in titles) await CollectLeavesAsync(title, context.HideNsfw, leaves, depth: 0, cancellationToken);
        var distinct = leaves.DistinctBy(item => item.Id).ToArray();
        if (leaves.Count > MaxTargets) return AssistantToolOutcome.Failed($"Choose a smaller group of at most {MaxTargets} titles. No partial card was created.");
        if (distinct.Length == 0) return AssistantToolOutcome.Failed("None of those titles has anything in the library to mark.");
        var watched = arguments.Value ?? true;
        var what = titles.Count == 1 && distinct.Length > 1
            ? $"{distinct.Length} episodes of “{titles[0].Title}”"
            : Names(distinct);
        return await ProposeAsync(AssistantActionKind.SetWatched, $"Mark {what} {(watched ? "watched" : "unwatched")}", distinct,
            new AssistantProposalValues(Watched: watched), context, cancellationToken);
    }

    private async Task CollectLeavesAsync(AssistantEntityFacts title, bool hideNsfw, List<AssistantEntityFacts> leaves, int depth, CancellationToken cancellationToken) {
        if (title.ChildCount == 0 || depth > 2) {
            if (title.Owned) leaves.Add(title);
            return;
        }
        if (title.ChildCount > 400) throw new AssistantRunException("Choose a smaller season or episode range. No partial card was created.");
        foreach (var child in await _catalog.ListChildrenAsync(title.Id, hideNsfw, 400, cancellationToken)) {
            if (leaves.Count > MaxTargets) return;
            await CollectLeavesAsync(child, hideNsfw, leaves, depth + 1, cancellationToken);
        }
    }
}

/// <summary>Proposes adding titles to or removing them from favorites.</summary>
public sealed class SetFavoriteTool(IAssistantCatalogReader catalog, IAssistantProposalStore proposals, TimeProvider clock)
    : ProposalTool<TitleActionArgs>(catalog, proposals, clock) {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.SetFavorite;

    /// <inheritdoc />
    protected override string Description =>
        "Propose adding titles to the person's favorites (value true) or removing them (value false). Shows an approval card.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Personal;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(TitleActionArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var (titles, error) = await ResolveAsync(arguments.EntityIds, context, cancellationToken);
        if (titles is null) return AssistantToolOutcome.Failed(error!);
        var favorite = arguments.Value ?? true;
        var summary = favorite ? $"Add {Names(titles)} to favorites" : $"Remove {Names(titles)} from favorites";
        return await ProposeAsync(AssistantActionKind.SetFavorite, summary, titles, new AssistantProposalValues(Favorite: favorite), context, cancellationToken);
    }
}

/// <summary>Proposes setting or clearing a rating.</summary>
public sealed class RateTitlesTool(IAssistantCatalogReader catalog, IAssistantProposalStore proposals, TimeProvider clock)
    : ProposalTool<RateTitlesArgs>(catalog, proposals, clock) {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.RateTitles;

    /// <inheritdoc />
    protected override string Description =>
        "Propose rating titles from 1 to 5 stars, or 0 to clear a rating. Shows an approval card.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Personal;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(RateTitlesArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        if (arguments.Stars is < 0 or > 5) return AssistantToolOutcome.Failed("Stars must be 0 to 5.");
        var (titles, error) = await ResolveAsync(arguments.EntityIds, context, cancellationToken);
        if (titles is null) return AssistantToolOutcome.Failed(error!);
        int? rating = arguments.Stars == 0 ? null : arguments.Stars;
        var summary = rating is { } stars
            ? $"Rate {Names(titles)} {stars} {(stars == 1 ? "star" : "stars")}"
            : $"Clear the rating on {Names(titles)}";
        return await ProposeAsync(AssistantActionKind.Rate, summary, titles, new AssistantProposalValues(Rating: rating), context, cancellationToken);
    }
}

/// <summary>Proposes adding titles to a collection.</summary>
public sealed class AddToCollectionTool(
    IAssistantCatalogReader catalog,
    IAssistantProposalStore proposals,
    ICollectionItemReadService collections,
    TimeProvider clock)
    : ProposalTool<AddToCollectionArgs>(catalog, proposals, clock) {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.AddToCollection;

    /// <inheritdoc />
    protected override string Description =>
        "Propose adding titles to one of the person's collections (collectionId from list_collections), or to a new collection " +
        "(newCollectionTitle). Shows an approval card.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Personal;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(AddToCollectionArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var (titles, error) = await ResolveAsync(arguments.EntityIds, context, cancellationToken);
        if (titles is null) return AssistantToolOutcome.Failed(error!);
        string collectionTitle;
        if (arguments.CollectionId is { } collectionId) {
            var options = await collections.ListMembershipOptionsAsync(context.HideNsfw, cancellationToken);
            var match = options.Items.FirstOrDefault(option => option.Id == collectionId);
            if (match is null) return AssistantToolOutcome.Failed("That is not one of the person's collections. Call list_collections.");
            collectionTitle = match.Title;
        } else if (arguments.NewCollectionTitle?.Trim() is { Length: > 0 } title) {
            collectionTitle = title.Length > 120 ? title[..120] : title;
        } else {
            return AssistantToolOutcome.Failed("Give a collectionId or a newCollectionTitle.");
        }
        var summary = arguments.CollectionId is null
            ? $"Create “{collectionTitle}” with {Names(titles)}"
            : $"Add {Names(titles)} to “{collectionTitle}”";
        return await ProposeAsync(AssistantActionKind.AddToCollection, summary, titles,
            new AssistantProposalValues(CollectionId: arguments.CollectionId, CollectionTitle: collectionTitle), context, cancellationToken);
    }
}

/// <summary>Proposes requesting wanted titles: ones the library knows about but has no file for.</summary>
public sealed class RequestTitlesTool(IAssistantCatalogReader catalog, IAssistantProposalStore proposals, TimeProvider clock)
    : ProposalTool<TitleActionArgs>(catalog, proposals, clock) {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.RequestTitles;

    /// <inheritdoc />
    protected override string Description =>
        "Propose requesting titles that are in the library as wanted but have no file yet (get_entity reports them as wanted). " +
        "Approving starts the usual search and download. Shows an approval card.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.RequestContent;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(TitleActionArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var (titles, error) = await ResolveAsync(arguments.EntityIds, context, cancellationToken);
        if (titles is null) return AssistantToolOutcome.Failed(error!);
        if (titles.Any(title => context.SeriesReports.Any(report => report.Scope.SeriesId == (title.SeriesId ?? title.Id))))
            return AssistantToolOutcome.Failed("Use the reviewed episode request tool for this series. Do not override exclusions.");
        var owned = titles.Where(title => title.Owned && title.ChildCount == 0).ToArray();
        if (owned.Length == titles.Count) return AssistantToolOutcome.Failed("Those titles are already in the library.");
        var wanted = titles.Except(owned).ToArray();
        return await ProposeAsync(AssistantActionKind.Request, $"Request {Names(wanted)}", wanted, new AssistantProposalValues(), context, cancellationToken);
    }
}

/// <summary>Lists the person's own collections.</summary>
public sealed class ListCollectionsTool(ICollectionItemReadService collections) : AssistantTool<ListCollectionsArgs> {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.ListCollections;

    /// <inheritdoc />
    protected override string Description => "List the person's own collections that titles can be added to, with their ids.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(ListCollectionsArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var options = await collections.ListMembershipOptionsAsync(context.HideNsfw, cancellationToken);
        var text = options.Items.Count == 0
            ? "The person has no collections yet."
            : string.Join('\n', options.Items.Select(option => $"“{option.Title}” (id {option.Id})"));
        return new AssistantToolOutcome(text, Output(options));
    }
}
