using Microsoft.EntityFrameworkCore;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Files;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Checks the shallow directory probe against real filesystem entries and stored scan snapshots.</summary>
[Trait("Category", "PostgreSQL")]
public sealed class AttentionStorageReaderTests {
    [Fact]
    public async Task ReportsOnlyAffectedRootsCountsDistinctPathsAndNeverChangesTheLibrary() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var folder = Directory.CreateTempSubdirectory("prismedia-storage-");
        try {
            LibraryRootRow Root(string name, bool accessible = false) {
                var path = Path.Combine(folder.FullName, name);
                if (accessible) Directory.CreateDirectory(path);
                var root = new LibraryRootRow { Id = Guid.NewGuid(), Label = name, Path = path };
                db.LibraryRoots.Add(root);
                return root;
            }
            void Remember(LibraryRootRow root, string name, JobType type = JobType.ScanLibrary) {
                db.ScannedFiles.Add(new ScannedFileRow {
                    LibraryRootId = root.Id, ScanKind = type.ToCode(), Path = Path.Combine(root.Path, name)
                });
            }

            var empty = Root("Empty", accessible: true);
            Remember(empty, "one");
            Remember(empty, "one", JobType.ScanGallery);
            Remember(empty, "two");
            var missing = Root("Missing");
            Remember(missing, "three");
            var offline = Root("Offline");
            offline.Label = offline.Path;
            var disabled = Root("Disabled");
            disabled.Enabled = false;
            Remember(disabled, "four");
            var hidden = Root("Restricted");
            hidden.IsNsfw = true;
            Remember(hidden, "five");
            Root("Never indexed", accessible: true);
            var partial = Root("Partial", accessible: true);
            Remember(partial, "six");
            Directory.CreateDirectory(Path.Combine(partial.Path, "empty-subfolder"));
            var dotFile = Root("Dot file", accessible: true);
            Remember(dotFile, "seven");
            await File.WriteAllTextAsync(Path.Combine(dotFile.Path, ".keep"), "original");
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var reader = new EfAttentionStorageReader(db, TestUserContext.Admin());
            var issues = await reader.ListAsync(true, default);
            Assert.Equal(3, issues.Count);
            var readable = Assert.Single(issues, issue => issue.LibraryRootId == empty.Id);
            Assert.True(readable.Empty);
            Assert.Equal(2, readable.AffectedFiles);
            var unavailable = Assert.Single(issues, issue => issue.LibraryRootId == missing.Id);
            Assert.False(unavailable.Empty);
            Assert.Equal(1, unavailable.AffectedFiles);
            var unindexed = Assert.Single(issues, issue => issue.LibraryRootId == offline.Id);
            Assert.False(unindexed.Empty);
            Assert.Equal(0, unindexed.AffectedFiles);
            Assert.DoesNotContain(folder.FullName, unindexed.Label);
            Assert.Contains(await reader.ListAsync(false, default), issue => issue.LibraryRootId == hidden.Id);
            Assert.Empty(await new EfAttentionStorageReader(db, TestUserContext.Member()).ListAsync(false, default));
            Assert.False(Directory.Exists(missing.Path));
            Assert.Empty(Directory.EnumerateFileSystemEntries(empty.Path));
            Assert.Equal("original", await File.ReadAllTextAsync(Path.Combine(dotFile.Path, ".keep")));
            Assert.Empty(db.ChangeTracker.Entries());
            Assert.Equal(8, await db.ScannedFiles.CountAsync());

            Directory.CreateDirectory(missing.Path);
            await File.WriteAllTextAsync(Path.Combine(missing.Path, "three"), "recovered");
            Assert.DoesNotContain(await reader.ListAsync(true, default), issue => issue.LibraryRootId == missing.Id);
        } finally {
            folder.Delete(recursive: true);
        }
    }
}
