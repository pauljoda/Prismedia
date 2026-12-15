using Prismedia.Application.Files;
using Prismedia.Application.Jobs.Scanning;

namespace Prismedia.Application.Tests.Jobs.Scanning;

/// <summary>Checks the boundary between routine change reconciliation and a suspected storage outage.</summary>
public sealed class ScanRemovalGuardTests {
    private static FileSignature FileAt(string path) => new(path, 1, 1);

    [Fact]
    public void RootWithOnlyAMarkerAndLeftoverSubtitlesStillProtectsMissingMedia() {
        var root = Directory.CreateTempSubdirectory();
        try {
            File.WriteAllText(Path.Combine(root.FullName, "README.txt"), "");
            File.WriteAllText(Path.Combine(root.FullName, ".keep"), "");
            var film = FileAt(Path.Combine(root.FullName, "Title.mkv"));
            var subtitle = FileAt(Path.Combine(root.FullName, "Title.srt"));
            File.WriteAllText(subtitle.Path, "");
            Assert.Equal([film.Path], ScanRemovalGuard.FindSuspectPaths(root.FullName,
                [film], [subtitle], new HashSet<string>(), default));
            Assert.Empty(ScanRemovalGuard.FindSuspectPaths(root.FullName,
                [subtitle], [film], new HashSet<string>(), default));
        } finally {
            root.Delete(true);
        }
    }

    [Fact]
    public void SkipsApprovedAndExcludedPathsAndRetainsEarlierHoldsInAPartiallyRestoredFolder() {
        var root = Path.GetFullPath("sample");
        var parent = Path.Combine(root, "Shelf");
        var held = FileAt(Path.Combine(parent, "Held.pdf")) with { StorageHold = true };
        var present = FileAt(Path.Combine(parent, "Back.pdf"));
        var sibling = FileAt(Path.Combine(parent, "Removed.pdf"));
        var ignored = FileAt(Path.Combine(root, "Private", "Book.pdf"));
        var moved = FileAt(Path.Combine(root, "Old", "Book.pdf")) with { RemovalApproved = true };
        var missing = FileAt(Path.Combine(root, "Private shelf", "Book.pdf"));
        var excluded = new HashSet<string>(FileSystemPathComparison.Comparer) { Path.Combine(root, "Private") };
        Assert.Equal([held.Path, missing.Path], ScanRemovalGuard.FindSuspectPaths(root,
            [held, sibling, ignored, moved, missing], [present], excluded, default));
    }
}
