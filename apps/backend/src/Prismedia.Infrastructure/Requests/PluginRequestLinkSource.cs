using Prismedia.Application.Plugins;
using Microsoft.Extensions.Logging;
using Prismedia.Application.Requests;
using Prismedia.Contracts.Plugins;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Plugins;

namespace Prismedia.Infrastructure.Requests;

/// <summary>Resolves provider links through plugins that declare link lookup.</summary>
public sealed class PluginRequestLinkSource(
    PluginCatalogService catalog,
    IdentifyRunnerSelector runners,
    ILogger<PluginRequestLinkSource> logger) : IPluginRequestLinkSource {
    private static readonly string LookupUrlAction = IdentifyAction.LookupUrl.ToCode();
    private static readonly TimeSpan PluginTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan TotalTimeout = TimeSpan.FromSeconds(45);

    /// <inheritdoc />
    public async Task<RequestLinkResolution> ResolveAsync(Uri link, RequestMediaKind? kind, bool hideNsfw, CancellationToken cancellationToken) {
        var descriptors = RequestKindRegistry.All
            .Where(item => item is { Committable: true, Discoverable: true })
            .Where(item => kind is { } wanted ? item.Kind == wanted : item.IsDefaultEntityRequest)
            .ToArray();
        var providers = (await catalog.ListInstalledProvidersAsync(cancellationToken))
            .Where(provider => provider is { Enabled: true, MissingAuthKeys.Count: 0 } && (!hideNsfw || !provider.IsNsfw))
            .Select(provider => (Provider: provider, Kinds: descriptors.Where(item => LooksUpLinks(provider, item)).ToArray()))
            .Where(item => item.Kinds.Length > 0)
            .Select(item => (item.Provider, item.Kinds, OwnSite: IsOwnSite(item.Provider, link)))
            .OrderByDescending(item => item.OwnSite)
            .ToArray();

        var problems = new List<string>();
        using var total = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        total.CancelAfter(TotalTimeout);
        foreach (var (provider, kinds, ownSite) in providers) {
            var matches = new List<RequestLinkMatch>();
            string? problem = null;
            foreach (var descriptor in kinds) {
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(total.Token);
                attempt.CancelAfter(PluginTimeout);
                try {
                    var (match, error) = await LookupAsync(provider, descriptor, link, hideNsfw, attempt.Token);
                    if (match is not null) matches.Add(match);
                    else problem ??= error;
                } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
                    problem = "It took too long to answer.";
                } catch (Exception exception) when (exception is not OperationCanceledException) {
                    logger.LogInformation(exception, "Plugin {PluginId} could not look up a link.", provider.Id);
                    problem ??= "It could not complete the lookup.";
                }
                if (total.IsCancellationRequested) break;
            }
            if (matches.Count > 0) return new RequestLinkResolution(matches, []);
            // Plugins for other sites are expected to reject the link, so only the site's own plugin explains itself.
            if (ownSite) problems.Add($"{provider.Name}: {problem ?? "It found no title at this link."}");
            if (total.IsCancellationRequested) break;
        }
        return new RequestLinkResolution([], problems);
    }

    private async Task<(RequestLinkMatch? Match, string? Error)> LookupAsync(
        PluginProvider provider, RequestKindDescriptor kind, Uri link, bool hideNsfw, CancellationToken cancellationToken) {
        if (await catalog.FindProviderAsync(provider.Id, kind.PluginKindCode, cancellationToken) is not { } plugin) return (null, null);
        var address = link.AbsoluteUri;
        var request = new IdentifyPluginRequest(
            ProtocolVersion: PluginProtocol.CurrentVersion,
            Action: IdentifyAction.LookupUrl,
            Auth: await catalog.GetAuthAsync(plugin.Manifest, cancellationToken),
            Entity: new IdentifyEntitySnapshot(Guid.NewGuid(), kind.PluginEntityKind, string.Empty, new Dictionary<string, string>(), []),
            Query: new IdentifyQuery(null, address, null),
            Hints: new IdentifyMatchHints(new Dictionary<string, string>(), [address], null, null),
            StructuralContext: null,
            IncludeNsfw: !hideNsfw,
            IncludeRelationshipDetails: false,
            IncludeStructuralChildren: false);
        var response = await runners.Resolve(plugin).IdentifyAsync(plugin, request, cancellationToken);
        if (!response.Ok) return (null, string.IsNullOrWhiteSpace(response.Error) ? null : response.Error);
        if (response.Result is not { Patch: not null } proposal ||
            !PluginRequestMetadataSource.IsCompatibleTarget(kind, proposal.TargetKind) ||
            LinkedIdentity(provider, kind, proposal, address) is not { } identity) {
            return (null, null);
        }
        return (new RequestLinkMatch(kind, provider.Name, new PluginIdentityRoute(provider.Id, identity), proposal), null);
    }

    /// <summary>
    /// The identity to request with. The one named by the link wins, which keeps an exact release apart
    /// from its release group. A link naming only another site's id uses the plugin's preferred identity.
    /// </summary>
    private static ExternalIdentity? LinkedIdentity(PluginProvider provider, RequestKindDescriptor kind, EntityMetadataProposal proposal, string address) {
        var ids = proposal.Patch!.ExternalIds;
        if (!ids.Values.Any(value => Names(address, value))) return null;
        var declared = PluginRequestMetadataSource.DeclaredLookupNamespaces(provider, kind.PluginKindCode)
            .Select(name => (Name: name, Value: ids.FirstOrDefault(pair => pair.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value))
            .Where(item => !string.IsNullOrWhiteSpace(item.Value))
            .OrderByDescending(item => Names(address, item.Value));
        foreach (var (name, value) in declared) {
            try {
                return new ExternalIdentity(name, value);
            } catch (ArgumentException) {
                // URL-shaped provider values are metadata, not persistent identities.
            }
        }
        return null;
    }

    /// <summary>True when <paramref name="value"/> stands on its own in the address, not inside a longer id.</summary>
    internal static bool Names(string address, string? value) {
        if (string.IsNullOrWhiteSpace(value)) return false;
        for (var at = address.IndexOf(value, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = address.IndexOf(value, at + 1, StringComparison.OrdinalIgnoreCase)) {
            var end = at + value.Length;
            if ((at == 0 || !char.IsLetterOrDigit(address[at - 1])) && (end == address.Length || !char.IsLetterOrDigit(address[end]))) return true;
        }
        return false;
    }

    private static bool LooksUpLinks(PluginProvider provider, RequestKindDescriptor kind) =>
        PluginRequestMetadataSource.DeclaredLookupNamespaces(provider, kind.PluginKindCode).Count > 0 &&
        provider.Supports.Any(support => PluginEntityKindCompatibility.SupportsKind(support, kind.PluginKindCode) &&
            support.Actions.Contains(LookupUrlAction, StringComparer.OrdinalIgnoreCase));

    private static bool IsOwnSite(PluginProvider provider, Uri link) =>
        link.Host.Replace(".", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal)
            .Contains(provider.Id, StringComparison.OrdinalIgnoreCase) ||
        provider.Supports.SelectMany(support => support.IdentityUrls ?? [])
            .Any(format => Uri.TryCreate(format.UrlTemplate, UriKind.Absolute, out var site) &&
                site.Host.Equals(link.Host, StringComparison.OrdinalIgnoreCase));
}
