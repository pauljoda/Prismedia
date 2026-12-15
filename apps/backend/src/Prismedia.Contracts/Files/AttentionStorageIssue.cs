namespace Prismedia.Contracts.Files;

/// <summary>One library whose directory could not be opened or appears unexpectedly empty.</summary>
/// <param name="LibraryRootId">The watched library to inspect.</param>
/// <param name="Label">Display label without a storage path.</param>
/// <param name="AffectedFiles">Distinct file paths remembered by scans, not a count of confirmed deletions.</param>
/// <param name="Empty">True when the directory was readable but empty, false when it could not be read.</param>
public sealed record AttentionStorageIssue(Guid LibraryRootId, string Label, int AffectedFiles, bool Empty);
