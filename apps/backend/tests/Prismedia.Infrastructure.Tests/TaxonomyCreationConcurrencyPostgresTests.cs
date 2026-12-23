using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Prismedia.Application.Integrations;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Plugins;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Media.Persistence;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Plugins;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// PostgreSQL regressions for scans, Identify, and metadata edits that name the same new person, studio,
/// and tag at the same moment. The in-memory provider has no transactions or advisory locks.
/// </summary>
public sealed class TaxonomyCreationConcurrencyPostgresTests {
    /// <summary>One way of giving an item metadata that can create taxonomy.</summary>
    public enum Writer { Sidecar, Comic, Identify, IdentifyChild, MissingCredits, Edit }

    [Theory]
    [Trait("Category", "PostgreSQL")]
    [InlineData(Writer.Sidecar, Writer.Sidecar)]
    [InlineData(Writer.Sidecar, Writer.Comic)]
    [InlineData(Writer.Comic, Writer.Comic)]
    [InlineData(Writer.Sidecar, Writer.Identify)]
    [InlineData(Writer.Identify, Writer.Edit)]
    [InlineData(Writer.Edit, Writer.Sidecar)]
    [InlineData(Writer.IdentifyChild, Writer.IdentifyChild)]
    [InlineData(Writer.MissingCredits, Writer.Sidecar)]
    public async Task SimultaneousWritersShareEachNewTaxonomyEntity(Writer firstWriter, Writer secondWriter) {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var firstItem = await SeedAsync(database, firstWriter);
        var secondItem = await SeedAsync(database, secondWriter);

        var pause = new FirstSavePause();
        await using var firstDb = database.CreateContext(pause);
        await using var secondDb = database.CreateContext();

        // The first writer has looked up every name and is about to save when the second one starts.
        var first = WriteAsync(firstDb, firstWriter, firstItem, "Ada Actor", "North Studio", "Noir");
        await pause.Reached.WaitAsync(TimeSpan.FromSeconds(30));
        var second = WriteAsync(secondDb, secondWriter, secondItem, "ada actor", "NORTH STUDIO", "noir");
        try {
            await WaitUntilFinishedOrBlockedAsync(database, second);
        } finally {
            pause.Release();
        }
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(30));

        await using var check = database.CreateContext();
        await AssertSharedAsync(check, EntityKind.Person, RelationshipKind.Cast, firstItem, secondItem);
        if (firstWriter != Writer.MissingCredits && secondWriter != Writer.MissingCredits) {
            await AssertSharedAsync(check, EntityKind.Studio, RelationshipKind.Studio, firstItem, secondItem);
            await AssertSharedAsync(check, EntityKind.Tag, RelationshipKind.Tags, firstItem, secondItem);
        }
    }

    [Theory]
    [Trait("Category", "PostgreSQL")]
    [InlineData(Writer.Sidecar)]
    [InlineData(Writer.Comic)]
    [InlineData(Writer.Identify)]
    [InlineData(Writer.Edit)]
    public async Task ALaterWriterReusesNamesWithAccentedCapitals(Writer writer) {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var firstItem = await SeedAsync(database, writer);
        var secondItem = await SeedAsync(database, writer);

        await using (var db = database.CreateContext()) {
            await WriteAsync(db, writer, firstItem, "Ángel Åström", "Élan", "Übersicht");
        }
        await using (var db = database.CreateContext()) {
            await WriteAsync(db, writer, secondItem, "ángel åström", "Élan", "ÜBERSICHT");
        }

        await using var check = database.CreateContext();
        await AssertSharedAsync(check, EntityKind.Person, RelationshipKind.Cast, firstItem, secondItem);
        await AssertSharedAsync(check, EntityKind.Studio, RelationshipKind.Studio, firstItem, secondItem);
        await AssertSharedAsync(check, EntityKind.Tag, RelationshipKind.Tags, firstItem, secondItem);
    }

    private static async Task AssertSharedAsync(
        PrismediaDbContext db, EntityKind kind, RelationshipKind relationship, Item first, Item second) {
        var kindCode = kind.ToCode();
        var relationshipCode = relationship.ToCode();
        var entity = Assert.Single(await db.Entities.Where(row => row.KindCode == kindCode).ToArrayAsync());
        var linkedIds = await db.EntityRelationshipLinks
            .Where(row => row.RelationshipCode == relationshipCode && row.TargetEntityId == entity.Id)
            .Select(row => row.EntityId)
            .ToArrayAsync();
        Assert.Equal(new[] { first.Id, second.Id }.Order(), linkedIds.Order());
    }

    /// <summary>The item that ends up with the links, below its season and series when it is an episode.</summary>
    private sealed record Item(Guid Id, Guid SeasonId, Guid SeriesId);

    private static async Task<Item> SeedAsync(PostgresTestDatabase database, Writer writer) {
        var item = new Item(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using var db = database.CreateContext();
        if (writer == Writer.IdentifyChild) {
            Add(item.SeriesId, EntityKind.VideoSeries, null);
            Add(item.SeasonId, EntityKind.VideoSeason, item.SeriesId);
            Add(item.Id, EntityKind.VideoEpisode, item.SeasonId);
        } else {
            Add(item.Id, writer == Writer.Comic ? EntityKind.Book : EntityKind.Video, null);
        }
        await db.SaveChangesAsync();
        return item;

        void Add(Guid id, EntityKind kind, Guid? parentId) {
            var now = DateTimeOffset.UtcNow;
            db.Entities.Add(new EntityRow {
                Id = id, KindCode = kind.ToCode(), Title = "Item", ParentEntityId = parentId, CreatedAt = now, UpdatedAt = now
            });
        }
    }

    private static async Task WriteAsync(
        PrismediaDbContext db, Writer writer, Item item, string person, string studio, string tag) {
        var token = CancellationToken.None;
        var scan = new LibraryScanPersistenceService(db);
        var apply = new EntityMetadataApplyService(db, new PluginArtworkServiceOptions(Path.GetTempPath()));
        var patch = EmptyPatch with { Tags = [tag], Studio = studio, Credits = [new CreditPatch(person, "actor", null, 0)] };
        string[] fields = [
            MetadataPatchField.Tags.ToCode(), MetadataPatchField.Studio.ToCode(), MetadataPatchField.Credits.ToCode()
        ];
        switch (writer) {
            case Writer.Sidecar:
                await scan.ApplyVideoSidecarMetadataBatchAsync(
                    [new(item.Id, new VideoSidecarMetadata { Performers = [person], Studio = studio, Tags = [tag] }, "Fallback", false)],
                    token);
                break;
            case Writer.Comic:
                await scan.ApplyComicInfoMetadataAsync(
                    item.Id, new ComicInfoMetadata { Creators = [person], Publisher = studio, Tags = [tag] }, false, token);
                break;
            case Writer.Identify:
                Assert.True(await apply.ApplyAsync(item.Id, Proposal(EntityKind.Video, item.Id, patch), fields, null, token));
                break;
            case Writer.IdentifyChild:
                var episode = Proposal(EntityKind.VideoEpisode, item.Id, patch);
                var season = Proposal(EntityKind.VideoSeason, item.SeasonId, EmptyPatch, episode);
                Assert.True(await apply.ApplyAsync(
                    item.SeriesId, Proposal(EntityKind.VideoSeries, item.SeriesId, EmptyPatch, season), [], null, token));
                break;
            case Writer.MissingCredits:
                Assert.Equal(
                    ExternalPeopleCreditsApplyResult.Applied,
                    await apply.ApplyIfMissingAsync(item.Id, Proposal(EntityKind.Video, item.Id, patch), token));
                break;
            case Writer.Edit:
                Assert.True(await apply.ApplyPatchAsync(item.Id, new EntityMetadataUpdateRequest(fields, patch), token));
                break;
        }
    }

    private static EntityMetadataPatch EmptyPatch { get; } = new(
        Title: null,
        Description: null,
        ExternalIds: new Dictionary<string, string>(),
        Urls: [],
        Tags: [],
        Studio: null,
        Credits: [],
        Dates: new Dictionary<string, string>(),
        Stats: new Dictionary<string, int>(),
        Positions: new Dictionary<string, int>(),
        Classification: null);

    private static EntityMetadataProposal Proposal(
        EntityKind kind, Guid targetId, EntityMetadataPatch patch, params EntityMetadataProposal[] children) =>
        new($"fixture:{targetId}", "fixture", kind, 1, "external-id", patch, [], children, [], TargetEntityId: targetId, Relationships: []);

    private static async Task WaitUntilFinishedOrBlockedAsync(PostgresTestDatabase database, Task writer) {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var connection = await database.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1 FROM pg_locks
                WHERE locktype = 'advisory' AND NOT granted
                  AND database = (SELECT oid FROM pg_database WHERE datname = current_database()))
            """,
            connection);
        while (!writer.IsCompleted && !(bool)(await command.ExecuteScalarAsync(timeout.Token))!) {
            await Task.Delay(20, timeout.Token);
        }
    }

    /// <summary>Holds the first writer at its first save, after its lookups and before its commit.</summary>
    private sealed class FirstSavePause : SaveChangesInterceptor {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reached => _reached.Task;

        public void Release() => _released.TrySetResult();

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) {
            _reached.TrySetResult();
            await _released.Task.WaitAsync(cancellationToken);
            return result;
        }
    }
}
