using Prismedia.Application.Plugins;
using Prismedia.Contracts.Plugins;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Requests;

/// <summary>One requestable title a provider link names.</summary>
/// <param name="Descriptor">Request kind of the title.</param>
/// <param name="ProviderName">Display name of the plugin that recognized the link.</param>
/// <param name="Route">Plugin and persistent identity to review or request it with.</param>
/// <param name="Proposal">Metadata the plugin returned.</param>
public sealed record RequestLinkMatch(
    RequestKindDescriptor Descriptor,
    string ProviderName,
    PluginIdentityRoute Route,
    EntityMetadataProposal Proposal);

/// <summary>Titles a link names, and why plugins that should know it could not answer.</summary>
/// <param name="Matches">One match per compatible kind, from the first plugin that recognized the link.</param>
/// <param name="Problems">Failures from plugins whose own site the link belongs to.</param>
public sealed record RequestLinkResolution(IReadOnlyList<RequestLinkMatch> Matches, IReadOnlyList<string> Problems);

/// <summary>Turns a web page on a metadata provider's site into the exact title to request.</summary>
public interface IPluginRequestLinkSource {
    /// <summary>
    /// Asks enabled plugins that look up links to resolve <paramref name="link"/>, plugins for that
    /// site first. A result counts only when one of its identities appears in the link, so a plugin
    /// can never answer with a different title.
    /// </summary>
    /// <param name="link">Absolute HTTP or HTTPS address.</param>
    /// <param name="kind">Limits the lookup to one request kind; null tries every discoverable kind.</param>
    /// <param name="hideNsfw">Whether adult plugins and results are left out.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<RequestLinkResolution> ResolveAsync(Uri link, RequestMediaKind? kind, bool hideNsfw, CancellationToken cancellationToken);
}
