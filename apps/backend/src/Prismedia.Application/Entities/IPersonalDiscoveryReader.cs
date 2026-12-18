using Prismedia.Contracts.Entities;

namespace Prismedia.Application.Entities;

/// <summary>Read-only, local recommendations limited to the active viewer's library.</summary>
public interface IPersonalDiscoveryReader {
    /// <summary>Returns explained recommendations without recording views or changing progress.</summary>
    Task<PersonalDiscovery> DiscoverAsync(bool hideNsfw, CancellationToken cancellationToken);
}
