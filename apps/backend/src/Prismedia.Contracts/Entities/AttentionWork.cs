namespace Prismedia.Contracts.Entities;

/// <summary>
/// An actionable queue with a complete count and a small ordered preview. Identify uses entity
/// identifiers and Downloads uses acquisition identifiers. No provider details or paths are exposed.
/// </summary>
public sealed record AttentionQueue(int Count, Guid[] PreviewIds);

/// <summary>Decisions awaiting an administrator. In-flight and historical activity is excluded.</summary>
public sealed record AttentionWork(
    AttentionQueue Matches, AttentionQueue IdentifyErrors,
    AttentionQueue ManualImports, AttentionQueue FailedDownloads);
