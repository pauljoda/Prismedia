using System.ComponentModel;
using System.Globalization;
using System.Text;
using Prismedia.Application.Collections;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Collections;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Tools;

/// <summary>Arguments shared by action tools that change a set of titles.</summary>
public sealed record TitleActionArgs(
    [property: Description("Ids of the titles to change, from a lookup or from the links in your earlier replies.")]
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
    [property: Description("Name of one of the person's existing collections.")]
    string? Collection = null,
    [property: Description("Name for a new collection. Use instead of collection.")]
    string? NewCollectionTitle = null);

/// <summary>Arguments for <see cref="RemoveFromCollectionTool"/>.</summary>
public sealed record RemoveFromCollectionArgs(
    [property: Description("Ids of the titles to take out.")] IReadOnlyList<Guid> EntityIds,
    [property: Description("Name of the person's collection.")] string Collection);

/// <summary>Arguments for <see cref="EditDetailsTool"/>.</summary>
public sealed record EditDetailsArgs(
    [property: Description("Ids of the items to correct. Title, description and releaseDate need exactly one item; tags can change on many.")]
    IReadOnlyList<Guid> EntityIds,
    [property: Description("New title.")] string? Title = null,
    [property: Description("New description.")] string? Description = null,
    [property: Description("New release date: YYYY, YYYY-MM or YYYY-MM-DD.")] string? ReleaseDate = null,
    [property: Description("Tags or genres to add. Use existing tag names where they fit; a new name creates a tag.")] IReadOnlyList<string>? AddTags = null,
    [property: Description("Tags or genres to remove.")] IReadOnlyList<string>? RemoveTags = null);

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
        var found = await catalog.ReadManyAsync(distinct, context.HideNsfw, cancellationToken);
        var missing = distinct.Except(found.Select(item => item.Id)).ToArray();
        return missing.Length > 0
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
        CancellationToken cancellationToken,
        string? shown = null) {
        var proposal = new AssistantProposal(Guid.CreateVersion7(clock.GetUtcNow()), context.RunId, context.UserId, action, summary,
            titles.Select(Target).ToArray(), values, AssistantProposalStatus.Pending, null);
        await proposals.AddAsync(proposal, cancellationToken);
        var view = proposal.ToView();
        context.Proposed(view);
        return new AssistantToolOutcome(
            $"Proposal shown to the person for approval: {summary}{(shown is null ? null : $" ({shown})")}. Nothing has changed yet; it applies only if they approve.",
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
        "Propose adding titles to one of the person's collections by name, or to a new collection. Put every title in one call. " +
        $"To take titles out, use {AssistantToolKind.RemoveFromCollection.ToCode()} instead. Shows an approval card.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Personal;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(AddToCollectionArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var (titles, error) = await ResolveAsync(arguments.EntityIds, context, cancellationToken);
        if (titles is null) return AssistantToolOutcome.Failed(error!);
        Guid? collectionId = null;
        string collectionTitle;
        if (arguments.Collection?.Trim() is { Length: > 0 } name) {
            var (match, problem) = await AssistantCollections.FindAsync(collections, name, context.HideNsfw, cancellationToken);
            if (match is null) return AssistantToolOutcome.Failed(problem!);
            (collectionId, collectionTitle) = (match.Id, match.Title);
        } else if (arguments.NewCollectionTitle?.Trim() is { Length: > 0 } title) {
            // A name they already use means that collection, not a second one called the same.
            var (existing, several) = await AssistantCollections.FindNamedAsync(collections, title, context.HideNsfw, cancellationToken);
            if (several is not null) return AssistantToolOutcome.Failed(several);
            collectionId = existing?.Id;
            collectionTitle = existing?.Title ?? (title.Length > 120 ? title[..120] : title);
        } else {
            return AssistantToolOutcome.Failed("Give the name of an existing collection, or a newCollectionTitle.");
        }
        if (collectionId is { } id) {
            var present = (await collections.ListItemsAsync(id, context.HideNsfw, cancellationToken)).Items.Select(item => item.EntityId).ToHashSet();
            var absent = titles.Where(title => !present.Contains(title.Id)).ToArray();
            if (absent.Length == 0) {
                return AssistantToolOutcome.Failed(
                    $"Already in “{collectionTitle}”: {Names(titles)}. No card was created. To take titles out, use {AssistantToolKind.RemoveFromCollection.ToCode()}.");
            }
            titles = absent;
        }
        var summary = collectionId is null
            ? $"Create “{collectionTitle}” with {Names(titles)}"
            : $"Add {Names(titles)} to “{collectionTitle}”";
        return await ProposeAsync(AssistantActionKind.AddToCollection, summary, titles,
            new AssistantProposalValues(CollectionId: collectionId, CollectionTitle: collectionTitle), context, cancellationToken);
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

/// <summary>Finds a collection the person can change by its name.</summary>
internal static class AssistantCollections {
    /// <summary>Returns the collection, or what to tell the model when none or several match.</summary>
    public static async Task<(CollectionMembershipOption? Match, string? Problem)> FindAsync(
        ICollectionItemReadService collections, string name, bool hideNsfw, CancellationToken cancellationToken) {
        var options = (await collections.ListMembershipOptionsAsync(hideNsfw, cancellationToken)).Items;
        var (match, several) = Choose(options, name);
        if (match is not null || several is not null) return (match, several);
        return (null, options.Count == 0
            ? "The person has no collections of their own yet."
            : $"The person has no collection of their own called “{name}”. Theirs are: {string.Join(", ", options.Select(option => $"“{option.Title}”"))}.");
    }

    /// <summary>Returns the collection already using a name, nothing when the name is free, or a problem when several share it.</summary>
    public static async Task<(CollectionMembershipOption? Match, string? Several)> FindNamedAsync(
        ICollectionItemReadService collections, string name, bool hideNsfw, CancellationToken cancellationToken) =>
        Choose((await collections.ListMembershipOptionsAsync(hideNsfw, cancellationToken)).Items, name);

    private static (CollectionMembershipOption? Match, string? Several) Choose(IReadOnlyList<CollectionMembershipOption> options, string name) {
        var matches = options.Where(option => string.Equals(option.Title, name, StringComparison.OrdinalIgnoreCase)
            || Guid.TryParse(name, out var id) && option.Id == id).ToArray();
        return matches.Length > 1
            ? (null, $"Several collections are called “{name}”. Pass one of these ids as the collection instead: {string.Join(", ", matches.Select(match => match.Id))}.")
            : (matches.FirstOrDefault(), null);
    }
}

/// <summary>Proposes taking titles out of a collection.</summary>
public sealed class RemoveFromCollectionTool(
    IAssistantCatalogReader catalog,
    IAssistantProposalStore proposals,
    ICollectionItemReadService collections,
    TimeProvider clock)
    : ProposalTool<RemoveFromCollectionArgs>(catalog, proposals, clock) {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.RemoveFromCollection;

    /// <inheritdoc />
    protected override string Description =>
        "Propose taking titles out of one of the person's collections. The titles stay in the library. Shows an approval card.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Personal;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(RemoveFromCollectionArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var (titles, error) = await ResolveAsync(arguments.EntityIds, context, cancellationToken);
        if (titles is null) return AssistantToolOutcome.Failed(error!);
        var (match, problem) = await AssistantCollections.FindAsync(collections, arguments.Collection?.Trim() ?? string.Empty, context.HideNsfw, cancellationToken);
        if (match is null) return AssistantToolOutcome.Failed(problem!);
        var items = (await collections.ListItemsAsync(match.Id, context.HideNsfw, cancellationToken)).Items.ToLookup(item => item.EntityId, item => item.Source);
        var absent = titles.Where(title => !items[title.Id].Any()).ToArray();
        if (absent.Length > 0) return AssistantToolOutcome.Failed($"Not in “{match.Title}”: {string.Join(", ", absent.Select(title => title.Title))}. No card was created.");
        var ruled = titles.Where(title => items[title.Id].All(source => source == CollectionItemSource.Dynamic)).ToArray();
        if (ruled.Length > 0) {
            return AssistantToolOutcome.Failed(
                $"The rules of “{match.Title}” put these in it, so they would come back: {string.Join(", ", ruled.Select(title => title.Title))}. The rules can be changed on the collection's page.");
        }
        return await ProposeAsync(AssistantActionKind.RemoveFromCollection, $"Take {Names(titles)} out of “{match.Title}”", titles,
            new AssistantProposalValues(CollectionId: match.Id, CollectionTitle: match.Title), context, cancellationToken);
    }
}

/// <summary>Proposes correcting stored details.</summary>
public sealed class EditDetailsTool(
    IAssistantCatalogReader catalog, IAssistantProposalStore proposals, IAssistantDetailsReader details, TimeProvider clock)
    : ProposalTool<EditDetailsArgs>(catalog, proposals, clock) {
    private const int MaxText = 5000;

    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.EditDetails;

    /// <inheritdoc />
    protected override string Description =>
        "Propose correcting an item's title, description or release date, or adding and removing tags and genres on one or many items. " +
        "Only pass what the person asked to change. Shows an approval card with the old and new values.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Command;

    /// <inheritdoc />
    protected override bool AdminOnly => true;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(EditDetailsArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var (titles, error) = await ResolveAsync(arguments.EntityIds, context, cancellationToken);
        if (titles is null) return AssistantToolOutcome.Failed(error!);
        var title = Clean(arguments.Title);
        var description = Clean(arguments.Description);
        var date = Clean(arguments.ReleaseDate);
        var add = Names(arguments.AddTags);
        var remove = Names(arguments.RemoveTags);
        if (title is null && description is null && date is null && add.Count == 0 && remove.Count == 0) return AssistantToolOutcome.Failed("Say what to change.");
        if (titles.Count > 1 && (title ?? description ?? date) is not null) {
            return AssistantToolOutcome.Failed("Title, description and release date can only change on one item at a time.");
        }
        if (title?.Length > 300 || description?.Length > MaxText) return AssistantToolOutcome.Failed("That text is too long.");
        if (date is not null && !IsDate(date)) return AssistantToolOutcome.Failed("releaseDate must look like 2012, 2012-05 or 2012-05-20.");

        var stored = await details.ReadAsync(titles.Select(item => item.Id).ToArray(), cancellationToken);
        // The card lists only what changes for at least one item.
        add = add.Where(tag => stored.Any(item => !item.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))).ToArray();
        remove = remove.Where(tag => stored.Any(item => item.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))).ToArray();
        var edit = new AssistantDetailsEdit(title, description, date, add, remove, []);
        var changing = stored.Where(item => !AssistantDetails.Same(item, AssistantDetails.After(item, edit))).ToArray();
        if (changing.Length == 0) return AssistantToolOutcome.Failed("Those details already are as asked. No card was created.");
        if (date is not null && AssistantDetails.Releases(AssistantDetails.After(changing[0], edit)) is var releases && releases[0].Value != date) {
            // The app shows the earliest date, so changing one of several would look like nothing happened.
            return AssistantToolOutcome.Failed(
                $"This item also has an earlier release date, {releases[0].Value} ({releases[0].Key}), which would still be the one shown. The person can edit all its dates on its page.");
        }
        edit = edit with { Changes = Changes(changing[0], edit) };
        var kept = titles.Where(item => changing.Any(stored => stored.EntityId == item.Id)).ToArray();
        var what = (title, description, date, add.Count + remove.Count) switch {
            (not null, null, null, 0) => $"Rename {Names(kept)} to “{title}”",
            (null, not null, null, 0) => $"Change the description of {Names(kept)}",
            (null, null, not null, 0) => $"Change the release date of {Names(kept)} to {date}",
            (null, null, null, _) => $"Change the tags of {Names(kept)}",
            _ => $"Correct the details of {Names(kept)}"
        };
        return await ProposeAsync(AssistantActionKind.EditDetails, what, kept, new AssistantProposalValues(Details: edit), context, cancellationToken, Shown(edit));
    }

    /// <summary>What the card shows, so the reply can repeat it without guessing the earlier values.</summary>
    private static string Shown(AssistantDetailsEdit edit) => string.Join("; ", edit.Changes
        .Where(change => change.Field != MetadataPatchField.Description.ToCode())
        .Select(change => $"{change.Field} from {change.Before ?? "nothing"} to {change.After}")
        .Concat(edit.AddTags.Select(tag => $"adds tag {tag}")).Concat(edit.RemoveTags.Select(tag => $"removes tag {tag}")));

    private static IReadOnlyList<AssistantDetailChange> Changes(AssistantStoredDetails stored, AssistantDetailsEdit edit) {
        var changes = new List<AssistantDetailChange>();
        var after = AssistantDetails.After(stored, edit);
        if (edit.Title is not null) changes.Add(new(MetadataPatchField.Title.ToCode(), stored.Title, after.Title));
        if (edit.Description is not null) changes.Add(new(MetadataPatchField.Description.ToCode(), stored.Description, edit.Description));
        if (edit.ReleaseDate is not null) changes.Add(new(MetadataPatchField.Dates.ToCode(), AssistantDetails.Releases(stored).Select(date => date.Value).FirstOrDefault(), edit.ReleaseDate));
        return changes;
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static IReadOnlyList<string> Names(IReadOnlyList<string>? names) =>
        (names ?? []).Select(name => name.Trim()).Where(name => name.Length is > 0 and <= 100).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToArray();

    private static bool IsDate(string text) => DateOnly.TryParseExact(text, ["yyyy", "yyyy-MM", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
