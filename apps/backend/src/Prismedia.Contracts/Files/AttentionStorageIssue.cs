namespace Prismedia.Contracts.Files;

/// <summary>One library with an availability problem or paused removals.</summary>
/// <param name="LibraryRootId">The watched library to inspect.</param>
/// <param name="Label">Display label without a storage path.</param>
/// <param name="AffectedFiles">Distinct file paths remembered by scans, not a count of confirmed deletions.</param>
/// <param name="Empty">True when the directory was readable but empty, false otherwise.</param>
/// <param name="Partial">The root is populated but scans are protecting previously indexed paths.</param>
public sealed record AttentionStorageIssue(Guid LibraryRootId, string Label, int AffectedFiles, bool Empty, bool Partial = false);
