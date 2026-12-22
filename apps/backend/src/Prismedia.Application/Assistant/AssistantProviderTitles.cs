using Prismedia.Application.Entities;
using Prismedia.Application.Plugins;
using Prismedia.Application.Requests;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Plugins;
using Prismedia.Contracts.Requests;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>Requests an approved provider title through the reviewed request pipeline, or returns null when its provider no longer lists it.</summary>
public delegate Task<RequestCommitResponse?> AssistantProviderTitleRequest(AssistantProviderRequest request, bool hideNsfw, CancellationToken cancellationToken);

/// <summary>What to look for by name.</summary>
/// <param name="Kind">Request kind.</param>
/// <param name="Title">Title to search for.</param>
/// <param name="Creator">Artist, author or channel that narrows the search.</param>
/// <param name="Year">Release year that narrows the search.</param>
/// <param name="PluginId">One plugin to ask; null asks every capable plugin.</param>
public sealed record AssistantProviderQuery(RequestMediaKind Kind, string Title, string? Creator, int? Year, string? PluginId);

/// <summary>
/// Finds titles in metadata providers and requests them. Lookups change nothing. Requests run the same
/// review and commit as the request page.
/// </summary>
public sealed class AssistantProviderTitles(
    IPluginCatalogService plugins,
    IPluginRequestLinkSource links,
    IPluginRequestSearchSource search,
    IPluginRequestProgressiveReviewSource reviews,
    IEntityExternalIdentityStore identities,
    IAssistantCatalogReader catalog) {
    /// <summary>Most plugins asked in one search.</summary>
    private const int MaxPlugins = 4;
    private static readonly TimeSpan PluginTimeout = TimeSpan.FromSeconds(20);

    // prism-vocab: external — plugin-declared search field keys that hold the main credit.
    private static readonly string[] CreatorFields = ["artist", "author", "creator", "channel"];

    /// <summary>Finds the title a provider link names.</summary>
    /// <param name="link">Provider page.</param>
    /// <param name="kind">Limits the lookup to one kind; null accepts any.</param>
    /// <param name="hideNsfw">Whether adult content is left out.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<AssistantProviderSearchResult> ResolveLinkAsync(Uri link, RequestMediaKind? kind, bool hideNsfw, CancellationToken cancellationToken) {
        var found = await links.ResolveAsync(link, kind, hideNsfw, cancellationToken);
        var titles = new List<AssistantProviderTitle>();
        foreach (var match in found.Matches) {
            titles.Add(await WithLocalAsync(match.Descriptor, Describe(match.Descriptor, match.ProviderName, match.Route, match.Proposal), hideNsfw, cancellationToken));
        }
        return new AssistantProviderSearchResult(titles, found.Problems);
    }

    /// <summary>Searches capable plugins by name, in their configured order.</summary>
    /// <param name="query">What to look for.</param>
    /// <param name="limit">Most results per plugin.</param>
    /// <param name="hideNsfw">Whether adult content is left out.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<AssistantProviderSearchResult> SearchAsync(AssistantProviderQuery query, int limit, bool hideNsfw, CancellationToken cancellationToken) {
        if (RequestKindRegistry.Find(query.Kind) is not { Discoverable: true, Committable: true } descriptor)
            return new AssistantProviderSearchResult([], [$"{query.Kind.ToCode()} titles cannot be searched on their own."]);
        var sources = (await plugins.ListInstalledProvidersAsync(cancellationToken))
            .Where(provider => provider is { Enabled: true, MissingAuthKeys.Count: 0 } && (!hideNsfw || !provider.IsNsfw))
            .Where(provider => query.PluginId is null || provider.Id.Equals(query.PluginId, StringComparison.OrdinalIgnoreCase))
            .Select(provider => (Provider: provider, Fields: FieldsFor(provider, descriptor, query)))
            .Where(source => source.Fields is not null)
            .Take(MaxPlugins)
            .ToArray();
        if (sources.Length == 0) return new AssistantProviderSearchResult([], [$"No enabled plugin can search for {descriptor.Plural.ToLowerInvariant()}."]);

        var titles = new List<AssistantProviderTitle>();
        var problems = new List<string>();
        foreach (var (provider, fields) in sources) {
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attempt.CancelAfter(PluginTimeout);
            IReadOnlyList<RequestSearchResult> results;
            try {
                results = await search.SearchAsync(descriptor, provider.Id, fields!, hideNsfw, attempt.Token, limit);
            } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
                problems.Add($"{provider.Name}: It took too long to answer.");
                continue;
            } catch (Exception exception) when (exception is PluginProviderUnavailableException or RequestSearchValidationException) {
                problems.Add($"{provider.Name}: {exception.Message}");
                continue;
            }
            foreach (var result in results.Where(result => result.ExternalIdentity is not null).Take(limit)) {
                var identity = result.ExternalIdentity!;
                titles.Add(await WithLocalAsync(descriptor, new AssistantProviderTitle(
                    new ProviderRequestTarget(descriptor.Kind.ToCode(), provider.Id, identity.Namespace, identity.Value),
                    provider.Name, result.Title, null, result.Year, result.Overview, result.PosterUrl), hideNsfw, cancellationToken));
            }
        }
        return new AssistantProviderSearchResult(titles, problems);
    }

    /// <summary>Reads one exact provider record with its requestable items, or null when it cannot be requested.</summary>
    /// <param name="target">Exact plugin record.</param>
    /// <param name="hideNsfw">Whether adult content is left out.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    internal async Task<(RequestKindDescriptor Descriptor, AssistantProviderTitle Title, RequestReviewResponse Review)?> ReviewAsync(
        ProviderRequestTarget target, bool hideNsfw, CancellationToken cancellationToken) {
        if (Parse(target) is not { } request || RequestKindRegistry.Find(request.Kind) is not { Discoverable: true, Committable: true } descriptor) return null;
        if (await reviews.StartReviewAsync(request, hideNsfw, cancellationToken) is not { } review) return null;
        var name = (await plugins.ListInstalledProvidersAsync(cancellationToken))
            .FirstOrDefault(provider => provider.Id.Equals(review.PluginId, StringComparison.OrdinalIgnoreCase))?.Name ?? review.PluginId;
        var title = Describe(descriptor, name, new PluginIdentityRoute(review.PluginId, review.ExternalIdentity), review.Proposal);
        return (descriptor, await WithLocalAsync(descriptor, title, hideNsfw, cancellationToken), review);
    }

    /// <summary>
    /// Builds the commit for an approved card from a fresh review. A container uses its preset or the
    /// chosen numbers; everything else requests the title itself.
    /// </summary>
    /// <exception cref="RequestCommitValidationException">Thrown when a chosen season or volume is no longer listed.</exception>
    internal static ReviewedRequestCommitRequest CommitFor(AssistantProviderRequest request, RequestReviewResponse review) {
        var descriptor = RequestKindRegistry.Find(review.Kind);
        MonitorPreset? preset = request.Preset is { } code && code.TryDecodeAs<MonitorPreset>(out var decoded) ? decoded : null;
        string[] selected = [];
        if (request.ItemNumbers is { Count: > 0 } numbers) {
            selected = ItemsByNumber(review, numbers) ?? throw new RequestCommitValidationException("Some of those items are no longer listed. Look the title up again.");
            // Chosen items never opt the person in to later releases.
            preset = MonitorPreset.None;
        } else if (descriptor?.IsContainer != true) {
            selected = [review.Proposal.ProposalId];
        }
        return new ReviewedRequestCommitRequest(review.Kind, review.PluginId, review.ExternalIdentity, review.Revision, selected, Preset: preset);
    }

    /// <summary>Parses a stored or model-supplied record into a review request, or null when it is malformed.</summary>
    internal static RequestReviewRequest? Parse(ProviderRequestTarget target) {
        if (!target.Kind.TryDecodeAs<RequestMediaKind>(out var kind) || string.IsNullOrWhiteSpace(target.PluginId)) return null;
        try {
            return new RequestReviewRequest(kind, target.PluginId, new ExternalIdentity(target.Namespace, target.Value));
        } catch (ArgumentException) {
            return null;
        }
    }

    /// <summary>Numbers of the direct items that can be chosen, in order.</summary>
    internal static IReadOnlyList<int> ItemNumbers(RequestReviewResponse review) =>
        DirectTargets(review).Select(target => target.Position).OfType<int>().Distinct().Order().ToArray();

    /// <summary>Proposal ids of the direct items with these numbers, or null when one is missing or repeated.</summary>
    internal static string[]? ItemsByNumber(RequestReviewResponse review, IReadOnlyList<int> numbers) {
        var direct = DirectTargets(review).ToLookup(target => target.Position);
        var wanted = numbers.Distinct().ToArray();
        return wanted.All(number => direct[number].Count() == 1) ? wanted.Select(number => direct[number].Single().ProposalId).ToArray() : null;
    }

    private static IEnumerable<RequestReviewTarget> DirectTargets(RequestReviewResponse review) {
        var direct = review.Proposal.Children.Where(child => !child.TargetKind.IsRelationship())
            .Select(child => child.ProposalId).ToHashSet(StringComparer.Ordinal);
        return review.Targets.Where(target => target.Requestable && direct.Contains(target.ProposalId));
    }

    private static AssistantProviderTitle Describe(RequestKindDescriptor descriptor, string providerName, PluginIdentityRoute route, EntityMetadataProposal proposal) {
        var patch = proposal.Patch!;
        var items = proposal.Children.Count(child => !child.TargetKind.IsRelationship());
        return new AssistantProviderTitle(
            new ProviderRequestTarget(descriptor.Kind.ToCode(), route.PluginId, route.Identity.Namespace, route.Identity.Value),
            providerName,
            string.IsNullOrWhiteSpace(patch.Title) ? route.Identity.Value : patch.Title,
            Creator(descriptor, patch),
            RequestProposalReading.YearFromDates(patch),
            patch.Description,
            RequestProposalReading.BestImage(proposal),
            ItemCount: items > 0 ? items : null,
            ItemNoun: descriptor.ChildNoun);
    }

    /// <summary>The credit people know a work by. Film and series casts are not one.</summary>
    private static string? Creator(RequestKindDescriptor descriptor, EntityMetadataPatch patch) => descriptor.Kind switch {
        RequestMediaKind.Book or RequestMediaKind.Audiobook => RequestProposalReading.AuthorFromCredits(patch),
        RequestMediaKind.Album or RequestMediaKind.Track => RequestProposalReading.PrimaryCredit(patch),
        _ => null
    };

    private async Task<AssistantProviderTitle> WithLocalAsync(
        RequestKindDescriptor descriptor, AssistantProviderTitle title, bool hideNsfw, CancellationToken cancellationToken) {
        var identity = new ExternalIdentity(title.Request.Namespace, title.Request.Value);
        var local = await identities.ResolveAsync(descriptor.WantedEntityKind, [identity], null, cancellationToken);
        return local.EntityId is { } id && await catalog.GetAsync(id, hideNsfw, cancellationToken) is { } facts
            ? title with { LocalEntityId = facts.Id, Owned = facts.Owned }
            : title;
    }

    /// <summary>Fills a plugin's own search form, or returns null when the plugin cannot search this kind from a title.</summary>
    private static IReadOnlyDictionary<string, string>? FieldsFor(PluginProvider provider, RequestKindDescriptor descriptor, AssistantProviderQuery query) {
        var supports = provider.Supports.Where(support => PluginEntityKindCompatibility.SupportsKind(support, descriptor.PluginKindCode)).ToArray();
        if (!supports.Any(support => support.Actions.Contains(IdentifyAction.LookupId.ToCode(), StringComparer.OrdinalIgnoreCase))) return null;
        var form = supports.FirstOrDefault(support => support.Actions.Contains(IdentifyAction.Search.ToCode(), StringComparer.OrdinalIgnoreCase))?.Search;
        var name = form?.Fields.Where(field => field.Type == PluginSearchFieldType.Text).OrderByDescending(field => field.Required).FirstOrDefault();
        if (form is null || name is null) return null;
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { [name.Key] = query.Title };
        if (query.Creator is { Length: > 0 } creator && form.Fields.FirstOrDefault(field => CreatorFields.Contains(field.Key, StringComparer.OrdinalIgnoreCase)) is { } credit)
            values.TryAdd(credit.Key, creator);
        // prism-vocab: external — a plugin's release year field. Its other years describe people.
        if (query.Year is { } year && form.Fields.FirstOrDefault(field => field.Type == PluginSearchFieldType.Year && field.Key == "year") is { } released)
            values.TryAdd(released.Key, year.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return form.Fields.All(field => !field.Required || values.ContainsKey(field.Key)) ? values : null;
    }
}
