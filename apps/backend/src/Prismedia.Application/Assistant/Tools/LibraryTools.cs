using System.ComponentModel;
using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Tools;

/// <summary>Arguments for the library shelf tools.</summary>
public sealed record LibraryShelfArgs(
    [property: Description("Optional Entity kind codes, comma separated, such as \"movie,video-series\". Omit for films, series and videos.")]
    string? Kinds = null,
    [property: Description("How many to list, 1 to 25. Defaults to 12.")]
    int? Limit = null);

/// <summary>
/// Lists one of the person's library shelves, the same ones Home shows, with the facts the
/// assistant needs to talk about each title.
/// </summary>
public abstract class LibraryShelfTool(IEntityReadService entities, IAssistantCatalogReader catalog) : AssistantTool<LibraryShelfArgs> {
    private static readonly string DefaultKinds = string.Join(',', EntityKind.Movie.ToCode(), EntityKind.VideoSeries.ToCode(), EntityKind.Video.ToCode());

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <summary>The shelf's filter and order.</summary>
    protected abstract EntityListQuery Shelf { get; }

    /// <summary>What to say when the shelf is empty.</summary>
    protected abstract string Empty { get; }

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(LibraryShelfArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var query = Shelf with {
            Kind = string.IsNullOrWhiteSpace(arguments.Kinds) ? DefaultKinds : arguments.Kinds,
            HideNsfw = context.HideNsfw,
            Limit = Math.Clamp(arguments.Limit ?? 12, 1, 25)
        };
        EntityShelfResponse shelf;
        try {
            shelf = await entities.ListShelfAsync(query, cancellationToken);
        } catch (ArgumentException) {
            return AssistantToolOutcome.Failed("Unknown kind. Use codes such as movie, video-series, video, book or album.");
        }
        var facts = new List<AssistantEntityFacts>();
        foreach (var item in shelf.Items) {
            if (await catalog.GetAsync(item.Id, context.HideNsfw, cancellationToken) is { } found) facts.Add(found);
        }
        var text = facts.Count == 0 ? Empty : string.Join('\n', facts.Select(GetEntityTool.Describe));
        return new AssistantToolOutcome(text, Output(facts), TitleIds: facts.Select(item => item.Id).ToArray());
    }
}

/// <summary>What the person is part-way through.</summary>
public sealed class ContinueWatchingTool(IEntityReadService entities, IAssistantCatalogReader catalog) : LibraryShelfTool(entities, catalog) {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.ContinueWatching;

    /// <inheritdoc />
    protected override string Description => "List what the person has started but not finished, most recent first.";

    /// <inheritdoc />
    protected override EntityListQuery Shelf => new() {
        Status = EntityListStatus.InProgress.ToCode(), Sort = EntityListSort.LastActive, SortDirection = EntitySortDirection.Descending
    };

    /// <inheritdoc />
    protected override string Empty => "Nothing in progress.";
}

/// <summary>What the person finished most recently.</summary>
public sealed class RecentlyWatchedTool(IEntityReadService entities, IAssistantCatalogReader catalog) : LibraryShelfTool(entities, catalog) {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.RecentlyWatched;

    /// <inheritdoc />
    protected override string Description => "List what the person finished most recently. For full dated history, use find_app_actions for consumption history.";

    /// <inheritdoc />
    protected override EntityListQuery Shelf => new() {
        Status = EntityListStatus.Watched.ToCode(), Sort = EntityListSort.LastActive, SortDirection = EntitySortDirection.Descending
    };

    /// <inheritdoc />
    protected override string Empty => "Nothing finished yet.";
}

/// <summary>What arrived in the library most recently.</summary>
public sealed class RecentlyAddedTool(IEntityReadService entities, IAssistantCatalogReader catalog) : LibraryShelfTool(entities, catalog) {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.RecentlyAdded;

    /// <inheritdoc />
    protected override string Description => "List what was added to the library most recently, newest first.";

    /// <inheritdoc />
    protected override EntityListQuery Shelf => new() {
        Sort = EntityListSort.DateAdded, SortDirection = EntitySortDirection.Descending, HasFile = true
    };

    /// <inheritdoc />
    protected override string Empty => "Nothing has been added.";
}
