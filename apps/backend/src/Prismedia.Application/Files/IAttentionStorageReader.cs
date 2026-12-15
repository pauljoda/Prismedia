using Prismedia.Contracts.Files;

namespace Prismedia.Application.Files;

/// <summary>Read-only storage warnings for the administrator's accessible libraries.</summary>
public interface IAttentionStorageReader {
    /// <summary>Checks root directories and stored scan warnings and reports one warning for each affected library.</summary>
    /// <param name="hideNsfw">Whether to exclude NSFW libraries even when the account allows them.</param>
    /// <param name="cancellationToken">Stops the read between library checks.</param>
    Task<IReadOnlyList<AttentionStorageIssue>> ListAsync(bool hideNsfw, CancellationToken cancellationToken);
}
