using Microsoft.EntityFrameworkCore;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Proves the review read model respects visibility and never reconciles stale queue rows.</summary>
[Trait("Category", "PostgreSQL")]
public sealed class AttentionWorkReaderTests {
    [Fact]
    public async Task CountsDecisionsInOrderWithoutPublishingHiddenOrIneligibleEntries() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var admin = TestUserContext.Admin();
        var now = DateTimeOffset.UtcNow;
        var all = new List<Guid>();
        Guid Queue(IdentifyQueueState state, bool hidden = false, bool onDisk = true, string candidates = "[]") {
            var id = Guid.NewGuid();
            all.Add(id);
            db.Entities.Add(new EntityRow {
                Id = id, KindCode = EntityKind.Movie.ToCode(), Title = "Example", IsNsfw = hidden,
                CreatedAt = now, UpdatedAt = now
            });
            if (onDisk) db.EntityFiles.Add(new EntityFileRow {
                Id = Guid.NewGuid(), EntityId = id, Role = EntityFileRole.Source,
                Path = $"/sample/{id}.mp4", CreatedAt = now, UpdatedAt = now
            });
            db.IdentifyQueueItems.Add(new IdentifyQueueItemRow {
                Id = Guid.NewGuid(), EntityId = id, State = state, CandidatesJson = candidates,
                ProposalJson = state == IdentifyQueueState.Proposal ? "{}" : null,
                CreatedAt = now.AddMinutes(all.Count), UpdatedAt = now
            });
            return id;
        }
        Guid Download(AcquisitionStatus status, Guid? entityId = null) {
            var id = Guid.NewGuid();
            db.Acquisitions.Add(new AcquisitionRow {
                Id = id, Kind = EntityKind.Movie, Title = "Download", EntityId = entityId, Status = status,
                CreatedAt = now, UpdatedAt = now
            });
            return id;
        }

        var hidden = Queue(IdentifyQueueState.Proposal, hidden: true);
        Queue(IdentifyQueueState.Search);
        Queue(IdentifyQueueState.Done);
        Queue(IdentifyQueueState.Searching);
        Queue(IdentifyQueueState.Proposal, onDisk: false);
        var choice = Queue(IdentifyQueueState.Search, candidates: "[{}]");
        var proposal = Queue(IdentifyQueueState.Proposal);
        var next = Queue(IdentifyQueueState.Proposal);
        Queue(IdentifyQueueState.Proposal);
        var error = Queue(IdentifyQueueState.Error);
        var import = Download(AcquisitionStatus.ManualImportRequired);
        var failed = Download(AcquisitionStatus.Failed, proposal);
        Download(AcquisitionStatus.Failed, hidden);
        Download(AcquisitionStatus.Downloading);
        Download(AcquisitionStatus.Imported);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var reader = new EfAttentionWorkReader(db, admin, new EfEntityLibraryVisibilityFilter(db, admin));
        var result = await reader.ReadAsync(true, default);
        Assert.Equal(4, result.Matches.Count);
        Assert.Equal([choice, proposal, next], result.Matches.PreviewIds);
        Assert.Equal([error], result.IdentifyErrors.PreviewIds);
        Assert.Equal([import], result.ManualImports.PreviewIds);
        Assert.Equal([failed], result.FailedDownloads.PreviewIds);
        var visible = await reader.ReadAsync(false, default);
        Assert.Equal(5, visible.Matches.Count);
        Assert.Equal(2, visible.FailedDownloads.Count);
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Equal(all.Count, await db.IdentifyQueueItems.CountAsync());
        Assert.Equal(5, await db.Acquisitions.CountAsync());
    }
}
