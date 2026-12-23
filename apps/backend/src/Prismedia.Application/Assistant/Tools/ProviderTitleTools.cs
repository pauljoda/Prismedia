using System.ComponentModel;
using System.Globalization;
using System.Text;
using Prismedia.Application.Plugins;
using Prismedia.Application.Requests;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Requests;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Tools;

/// <summary>Arguments for <see cref="FindProviderTitlesTool"/>.</summary>
public sealed record FindProviderTitlesArgs(
    [property: Description("A provider web page the person gave, exactly as they wrote it. When set, title is not needed.")]
    string? Link = null,
    [property: Description("What kind of title it is. Required with title. Omit with a link unless the person said the kind.")]
    string? Kind = null,
    [property: Description("Title to search for, without the artist, author or year.")]
    string? Title = null,
    [property: Description("Artist, author or channel, when known.")]
    string? Creator = null,
    [property: Description("Release year, when known.")]
    int? Year = null,
    [property: Description("Id of one plugin to ask, when the person named a provider. Omit to ask every capable plugin.")]
    string? PluginId = null,
    [property: Description("Most results per provider, 1 to 10. Defaults to 5.")]
    int? Limit = null);

/// <summary>Finds titles in metadata providers from a link or a name.</summary>
public sealed class FindProviderTitlesTool(AssistantProviderTitles titles) : AssistantTool<FindProviderTitlesArgs> {
    private const int OverviewCharacters = 280;

    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.FindProviderTitles;

    /// <inheritdoc />
    protected override string Description =>
        "Find a film, series, album, artist, book or comic in the configured metadata providers, whether or not it is in the library. " +
        "Pass the link when the person gives one; it resolves to that exact release. Otherwise pass kind and title. " +
        $"Kinds: {string.Join(", ", RequestKindRegistry.All.Where(item => item is { Discoverable: true, Committable: true }).Select(item => item.Kind.ToCode()))}. " +
        $"Changes nothing and needs no approval. Pass a result's codes to {AssistantToolKind.RequestProviderTitle.ToCode()} to request it.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.ReadExternal;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(FindProviderTitlesArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        RequestMediaKind? kind = null;
        if (arguments.Kind?.Trim() is { Length: > 0 } code) {
            if (!code.TryDecodeAs<RequestMediaKind>(out var decoded)) return AssistantToolOutcome.Failed($"{code} is not a kind this tool knows.");
            kind = decoded;
        }

        AssistantProviderSearchResult found;
        if (arguments.Link?.Trim() is { Length: > 0 } link) {
            if (!Uri.TryCreate(link, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp)
                return AssistantToolOutcome.Failed("That is not a web link. Search by title instead.");
            found = await titles.ResolveLinkAsync(address, kind, context.HideNsfw, cancellationToken);
        } else {
            if (kind is not { } searched || arguments.Title?.Trim() is not { Length: > 0 } title)
                return AssistantToolOutcome.Failed("Give a link, or a kind and a title.");
            found = await titles.SearchAsync(new AssistantProviderQuery(searched, title, arguments.Creator?.Trim(), arguments.Year, arguments.PluginId?.Trim()),
                Math.Clamp(arguments.Limit ?? 5, 1, 10), context.HideNsfw, cancellationToken);
        }

        var cited = found.Titles.Select(title => title with {
            Evidence = context.Record(new AssistantEvidenceView(string.Empty, AssistantEvidenceKind.ProviderRecord.ToCode(), title.LocalEntityId,
                Summary(title), null, null, null, title.ProviderName, title.ImageUrl))
        }).ToArray();
        // With a stated problem, "try once more" would contradict it.
        var text = new StringBuilder(cited.Length > 0 ? "Provider titles:" : found.Problems.Count > 0 ? "No provider title was found."
            : "No provider title matched. A busy provider can also answer with nothing, so try once more before saying it does not exist.");
        for (var index = 0; index < cited.Length; index++) {
            var title = cited[index];
            var state = title switch {
                { LocalEntityId: null } => "NOT IN LIBRARY",
                { Owned: true } => $"IN LIBRARY with a file, entity id {title.LocalEntityId}",
                _ => $"KNOWN TO LIBRARY, entity id {title.LocalEntityId}; check get_entity for what is missing"
            };
            text.Append(CultureInfo.InvariantCulture, $"\n{index + 1}. [{title.Evidence!.Ref}] {state}. {title.Evidence.Text}")
                .Append(CultureInfo.InvariantCulture, $"\n   kind={title.Request.Kind} pluginId={title.Request.PluginId} namespace={title.Request.Namespace} value={title.Request.Value}");
        }
        foreach (var problem in found.Problems) text.Append("\nProblem: ").Append(problem);
        return new AssistantToolOutcome(text.ToString(), Output(found with { Titles = cited }));
    }

    private static string Summary(AssistantProviderTitle title) {
        var text = new StringBuilder($"{title.ProviderName} {title.Request.Kind} \"{title.Title}\"");
        if (title.Creator is { } creator) text.Append(" by ").Append(creator);
        if (title.Year is { } year) text.Append(CultureInfo.InvariantCulture, $" ({year})");
        if (title.Overview is { Length: > 0 } overview) text.Append(": ").Append(overview.Length > OverviewCharacters ? overview[..OverviewCharacters] + "…" : overview);
        return text.ToString();
    }
}

/// <summary>Arguments for <see cref="RequestProviderTitleTool"/>.</summary>
public sealed record RequestProviderTitleArgs(
    [property: Description("kind from find_provider_titles.")] string Kind,
    [property: Description("pluginId from find_provider_titles.")] string PluginId,
    [property: Description("namespace from find_provider_titles.")] string Namespace,
    [property: Description("value from find_provider_titles.")] string Value,
    [property: Description("For a series, author, artist or comic series: all (everything, and new releases later), missing (everything not in the library, without following new releases) or future (only new releases from now on).")]
    string? Preset = null,
    [property: Description("Season or volume numbers, when the person wants only some of them. Use instead of preset.")]
    IReadOnlyList<int>? ItemNumbers = null);

/// <summary>Proposes requesting one provider title. Approving runs the normal request pipeline.</summary>
public sealed class RequestProviderTitleTool(
    AssistantProviderTitles titles, IAssistantProposalStore proposals, TimeProvider clock) : AssistantTool<RequestProviderTitleArgs> {
    private const int TitleCharacters = 120;
    private const int OverviewCharacters = 600;

    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.RequestProviderTitle;

    /// <inheritdoc />
    protected override string Description =>
        $"Propose requesting one title from {AssistantToolKind.FindProviderTitles.ToCode()} that the library does not have. Shows an approval card with the " +
        "provider's artwork and details. Approving adds the title and starts the usual search and download.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.RequestContent;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(RequestProviderTitleArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var target = new ProviderRequestTarget(arguments.Kind ?? string.Empty, arguments.PluginId ?? string.Empty,
            arguments.Namespace ?? string.Empty, arguments.Value ?? string.Empty);
        (RequestKindDescriptor Descriptor, AssistantProviderTitle Title, RequestReviewResponse Review)? found;
        try {
            found = await titles.ReviewAsync(target, context.HideNsfw, cancellationToken);
        } catch (PluginProviderUnavailableException error) {
            return AssistantToolOutcome.Failed(error.Message);
        }
        if (found is not var (descriptor, title, review))
            return AssistantToolOutcome.Failed($"The provider has no such title. Use the codes {AssistantToolKind.FindProviderTitles.ToCode()} returned in this reply.");
        // Ebook and audiobook share one library Book, so an owned Book may still lack the requested format. The commit decides.
        if (title.Owned && !descriptor.IsContainer && descriptor.BookRendition is null)
            return AssistantToolOutcome.Failed($"That title is already in the library with a file (entity id {title.LocalEntityId}).");

        var numbers = arguments.ItemNumbers?.Distinct().Order().ToArray() ?? [];
        var choosesItems = descriptor.IsContainer || descriptor.ReviewSelection == RequestReviewSelection.DirectChildrenWhenPresent && title.ItemCount > 0;
        MonitorPreset? preset = null;
        if (!choosesItems) {
            numbers = [];
        } else if (numbers.Length > 0) {
            if (AssistantProviderTitles.ItemsByNumber(review, numbers) is null) {
                var known = AssistantProviderTitles.ItemNumbers(review);
                return AssistantToolOutcome.Failed(known.Count == 0
                    ? "This provider does not number its items. The person can choose them on the request page from the cited result."
                    : $"Choose from these {title.ItemNoun} numbers: {string.Join(", ", known)}.");
            }
        } else if (!descriptor.IsContainer) {
            return AssistantToolOutcome.Failed($"This is a set of {title.ItemCount} items. Ask which ones and pass itemNumbers, or cite the result so the person can choose on the request page.");
        } else if (arguments.Preset is { } code && code.TryDecodeAs<MonitorPreset>(out var decoded) && decoded != MonitorPreset.None) {
            preset = decoded;
        } else {
            return AssistantToolOutcome.Failed(
                $"Give a preset ({MonitorPreset.All.ToCode()}, {MonitorPreset.Missing.ToCode()} or {MonitorPreset.Future.ToCode()}) or itemNumbers. Ask the person if they did not say.");
        }

        if (title.Overview is { Length: > OverviewCharacters } overview) title = title with { Overview = overview[..OverviewCharacters] + "…" };
        var summary = Summary(title, preset, numbers);
        var proposal = new AssistantProposal(Guid.CreateVersion7(clock.GetUtcNow()), context.RunId, context.UserId, AssistantActionKind.Request, summary, [],
            new AssistantProposalValues(Provider: new AssistantProviderRequest(title, preset?.ToCode(), numbers.Length > 0 ? numbers : null)),
            AssistantProposalStatus.Pending, null);
        await proposals.AddAsync(proposal, cancellationToken);
        var view = proposal.ToView();
        context.Proposed(view);
        return new AssistantToolOutcome($"Approval card shown: {summary}. Nothing is requested unless the person approves it.", Output(view));
    }

    private static string Summary(AssistantProviderTitle title, MonitorPreset? preset, IReadOnlyList<int> numbers) {
        var name = title.Title.Length > TitleCharacters ? title.Title[..TitleCharacters] + "…" : title.Title;
        var noun = title.ItemNoun ?? "item";
        var items = noun.EndsWith('s') ? noun : noun + "s";
        return preset switch {
            _ when numbers.Count > 0 => $"Request {(numbers.Count == 1 ? noun : items)} {string.Join(", ", numbers)} of “{name}”",
            MonitorPreset.All => $"Request every {noun} of “{name}” and follow new releases",
            MonitorPreset.Missing => $"Request missing {items} of “{name}”",
            MonitorPreset.Future => $"Follow “{name}” for new releases",
            _ => title.Creator is { } creator ? $"Request “{name}” by {creator}" : $"Request “{name}”"
        };
    }
}
