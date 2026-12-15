using Prismedia.Contracts.Entities;

namespace Prismedia.Application.Entities;

/// <summary>Reads persisted review queues without reconciling work or contacting providers.</summary>
public interface IAttentionWorkReader {
    /// <summary>Returns counts and destinations within the current administrator’s visibility scope.</summary>
    Task<AttentionWork> ReadAsync(bool hideNsfw, CancellationToken cancellationToken);
}
