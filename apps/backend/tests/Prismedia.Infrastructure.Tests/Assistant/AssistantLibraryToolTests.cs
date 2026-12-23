using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Application.Assistant.Tools;
using Prismedia.Application.Collections;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Collections;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Assistant;
using Prismedia.Infrastructure.Collections;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Entities.Thumbnails;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Plugins;

namespace Prismedia.Infrastructure.Tests.Assistant;

/// <summary>What the chat's library lookups, totals and corrections do against real data.</summary>
public sealed class AssistantLibraryToolTests {
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task BrowsingCombinesGenrePersonYearAndWatchedStateAndNamesWhatDoesNotExist() {
        await using var library = await Library.CreateAsync();
        var horror = library.Add(EntityKind.Tag, "Horror");
        library.Add(EntityKind.Tag, "Horror Comedy");
        var director = library.Add(EntityKind.Person, "Sofía Beltrán");
        var fits = library.Add(EntityKind.Movie, "Fits", released: "2004-10-01", tags: [horror], credits: [director]);
        library.Add(EntityKind.Movie, "Too new", released: "2015", tags: [horror], credits: [director]);
        library.Add(EntityKind.Movie, "Other genre", released: "2003", credits: [director]);
        library.Add(EntityKind.Movie, "Other director", released: "2003", tags: [horror]);
        var seen = library.Add(EntityKind.Movie, "Seen", released: "2001-02", tags: [horror], credits: [director]);
        library.Db.UserEntityStates.Add(new UserEntityStateRow { UserId = library.User.UserId, EntityId = seen, CompletedAt = Now, LastActiveAt = Now, UpdatedAt = Now });
        await library.Db.SaveChangesAsync();

        var result = await library.RunAsync(library.Browse, new { kinds = new[] { "movie" }, tags = new[] { "horror" }, people = new[] { "Sofia Beltran" }, yearTo = 2009, status = "unwatched" });
        Assert.Null(result.Error);
        Assert.Equal([fits], result.TitleIds!);
        Assert.Contains("2004", result.ModelText);

        var unknown = await library.RunAsync(library.Browse, new { tags = new[] { "Horrror" } });
        Assert.Contains("Horror", unknown.Error);
        Assert.StartsWith("There is no argument genre.", (await library.RunAsync(library.Browse, new { genre = "Horror" })).ModelText);
    }

    [Fact]
    public async Task TotalsAddEpisodesUpBySeriesAndCompareWithThePeriodBefore() {
        await using var library = await Library.CreateAsync();
        var series = library.Add(EntityKind.VideoSeries, "Harbor Lights");
        var season = library.Add(EntityKind.VideoSeason, "Season 1", parent: series);
        var first = library.Add(EntityKind.VideoEpisode, "One", parent: season);
        var second = library.Add(EntityKind.VideoEpisode, "Two", parent: season);
        var film = library.Add(EntityKind.Movie, "A film");
        var today = DateOnly.FromDateTime(Now.Date);
        library.Watched(first, today, 1800);
        library.Watched(second, today.AddDays(-2), 1800);
        library.Watched(film, today.AddDays(-3), 3000);
        library.Watched(film, today.AddDays(-40), 600);
        library.Watched(film, today, 90_000, Guid.NewGuid());
        await library.Db.SaveChangesAsync();

        var result = await library.RunAsync(new ReadStatsTool(new EfAssistantStatsReader(library.Db, library.Catalog, library.User),
            new EntityConcurrencyTestSupport.FixedTimeProvider(Now)), new { });

        Assert.Equal([series, film], result.TitleIds!);
        Assert.Contains("1 h 50 min watching", result.ModelText);
        Assert.Contains("before that: 10 min watching", result.ModelText);
    }

    [Fact]
    public async Task ACorrectionChangesOnlyWhatWasAskedAndUndoKeepsNewerEdits() {
        await using var library = await Library.CreateAsync();
        var drama = library.Add(EntityKind.Tag, "Drama");
        var western = library.Add(EntityKind.Tag, "Western");
        var film = library.Add(EntityKind.Movie, "Coper Sky", released: "2001-09-09", tags: [drama, western]);
        library.Db.EntityDescriptions.Add(new EntityDescriptionRow { EntityId = film, Value = "A telegraph operator.", UpdatedAt = Now });
        await library.Db.SaveChangesAsync();
        var reader = new EfAssistantDetailsReader(library.Db);
        async Task<AssistantStoredDetails> Read() => Assert.Single(await reader.ReadAsync([film], default));
        var before = await Read();

        var service = library.Proposals(details: reader);
        var card = library.Card(AssistantActionKind.EditDetails, film, new AssistantProposalValues(
            Details: new AssistantDetailsEdit("Copper Sky", null, "2002", ["Adventure"], ["western"], [])));
        await service.DecideAsync(card, true, default);

        var after = await Read();
        Assert.Equal(("Copper Sky", "A telegraph operator."), (after.Title, after.Description));
        Assert.Equal("2002", Assert.Single(after.Dates).Value);
        Assert.Equal(["Drama", "Adventure"], after.Tags);

        await library.Db.Entities.Where(entity => entity.Id == film).ExecuteUpdateAsync(update => update.SetProperty(entity => entity.Title, "My title"));
        library.Db.ChangeTracker.Clear();
        await service.UndoAsync(card, default);
        Assert.Equal("My title", (await Read()).Title);
        Assert.Equal(["Drama", "Adventure"], (await Read()).Tags);

        await library.Db.Entities.Where(entity => entity.Id == film).ExecuteUpdateAsync(update => update.SetProperty(entity => entity.Title, "Copper Sky"));
        library.Db.ChangeTracker.Clear();
        await service.UndoAsync(card, default);
        var restored = await Read();
        Assert.True(AssistantDetails.Same(before, restored));
        Assert.Equal(before.Tags, restored.Tags);
    }

    [Fact]
    public async Task CorrectionsNeedAnAdministratorEvenWithACardInHand() {
        await using var library = await Library.CreateAsync(admin: false);
        var film = library.Add(EntityKind.Movie, "Up");
        await library.Db.SaveChangesAsync();
        var card = library.Card(AssistantActionKind.EditDetails, film, new AssistantProposalValues(Details: new AssistantDetailsEdit("Down", null, null, [], [], [])));

        Assert.Equal(AssistantDecisionOutcome.AdminRequired, (await library.Proposals(new EfAssistantDetailsReader(library.Db)).DecideAsync(card, true, default)).Outcome);
        Assert.Equal("Up", (await library.Db.Entities.AsNoTracking().SingleAsync(entity => entity.Id == film)).Title);
    }

    [Fact]
    public async Task ATitleTakenOutOfACollectionReturnsToItsPlace() {
        await using var library = await Library.CreateAsync();
        var films = Enumerable.Range(1, 3).Select(number => library.Add(EntityKind.Movie, $"Film {number}")).ToArray();
        var collection = library.Add(EntityKind.Collection, "Rainy Sundays");
        library.Db.CollectionDetails.Add(new CollectionDetailRow { EntityId = collection, OwnerUserId = library.User.UserId });
        await library.Db.SaveChangesAsync();
        await library.Collections.AddItemsAsync(collection, new CollectionAddItemsRequest(films.Select(id => new CollectionItemReference(EntityKind.Movie, id)).ToArray()), default);
        async Task<Guid[]> Order() => await library.Db.CollectionItemDetails.AsNoTracking().Where(item => item.CollectionEntityId == collection)
            .OrderBy(item => item.SortOrder).Select(item => item.ItemEntityId).ToArrayAsync();

        var service = library.Proposals();
        var card = library.Card(AssistantActionKind.RemoveFromCollection, films[1], new AssistantProposalValues(CollectionId: collection));
        await service.DecideAsync(card, true, default);
        Assert.Equal([films[0], films[2]], await Order());

        await service.UndoAsync(card, default);
        Assert.Equal(films, await Order());
    }

    [Fact]
    public async Task AddingUsesTheCollectionThatAlreadyHasTheNameAndSkipsWhatIsInIt() {
        await using var library = await Library.CreateAsync();
        var films = Enumerable.Range(1, 2).Select(number => library.Add(EntityKind.Movie, $"Film {number}")).ToArray();
        var collection = library.Add(EntityKind.Collection, "Rainy Sundays");
        library.Db.CollectionDetails.Add(new CollectionDetailRow { EntityId = collection, OwnerUserId = library.User.UserId });
        await library.Db.SaveChangesAsync();
        await library.Collections.AddItemsAsync(collection, new CollectionAddItemsRequest([new CollectionItemReference(EntityKind.Movie, films[0])]), default);

        var added = await library.RunAsync(library.AddToCollection, new { entityIds = films, newCollectionTitle = "rainy sundays" });
        Assert.Null(added.Error);
        var card = Assert.Single(library.Cards);
        Assert.Equal(collection, card.Values.CollectionId);
        Assert.Equal([films[1]], card.Targets.Select(target => target.EntityId));

        var again = await library.RunAsync(library.AddToCollection, new { entityIds = new[] { films[0] }, collection = "Rainy Sundays" });
        Assert.NotNull(again.Error);
        Assert.Single(library.Cards);
    }

    /// <summary>A small library with the services the chat tools use.</summary>
    private sealed class Library : IAsyncDisposable {
        private readonly PostgresTestDatabase _database;
        private readonly MemoryProposals _cards = new();
        private readonly EfEntityReadService _entities;

        private Library(PostgresTestDatabase database, bool admin) {
            _database = database;
            Db = database.CreateContext();
            User = admin ? TestUserContext.Admin(Guid.NewGuid()) : TestUserContext.MemberAs(Guid.NewGuid());
            var visibility = new EfEntityLibraryVisibilityFilter(Db, User);
            Catalog = new EfAssistantCatalogReader(Db, visibility, User);
            _entities = new EfEntityReadService(Db, User, EntityConcurrencyTestSupport.CreateRepository(Db, User.UserId), ThumbnailContributors.For(Db),
                new EfEntityProgressTopologyResolver(Db));
            Browse = new BrowseLibraryTool(_entities, Catalog, TimeProvider.System);
            var query = new EfEntityCatalogQuery(Db, visibility);
            Collections = new CollectionCommandService(new CollectionCommandPersistence(Db, query), _entities, null!, null!, User);
            Items = new CollectionItemReadService(Db, _entities, User, query);
            AddToCollection = new AddToCollectionTool(Catalog, _cards, Items, TimeProvider.System);
        }

        public PrismediaDbContext Db { get; }
        public Prismedia.Application.Security.ICurrentUserContext User { get; }
        public EfAssistantCatalogReader Catalog { get; }
        public BrowseLibraryTool Browse { get; }
        public AddToCollectionTool AddToCollection { get; }
        public IReadOnlyCollection<AssistantProposal> Cards => _cards.Items.Values;
        public CollectionCommandService Collections { get; }
        public CollectionItemReadService Items { get; }

        public static async Task<Library> CreateAsync(bool admin = true) {
            var library = new Library(await PostgresTestDatabase.CreateAsync(), admin);
            library.Db.Users.Add(new UserRow { Id = library.User.UserId, Username = "viewer", NormalizedUsername = "VIEWER", DisplayName = "Viewer", CreatedAt = Now, UpdatedAt = Now });
            return library;
        }

        public Guid Add(EntityKind kind, string title, Guid? parent = null, string? released = null, Guid[]? tags = null, Guid[]? credits = null) {
            var id = Guid.NewGuid();
            Db.Entities.Add(new EntityRow { Id = id, KindCode = kind.ToCode(), Title = title, ParentEntityId = parent, CreatedAt = Now, UpdatedAt = Now });
            Db.EntityFiles.Add(new EntityFileRow { Id = Guid.NewGuid(), EntityId = id, Role = EntityFileRole.Source, Path = $"/media/{id}", CreatedAt = Now, UpdatedAt = Now });
            if (released is not null) {
                Db.EntityDates.Add(new EntityDateRow {
                    EntityId = id, Code = EntityDateType.Release.ToCode(), Value = released, UpdatedAt = Now,
                    SortableValue = new DateOnly(int.Parse(released[..4]), 1, 1)
                });
            }
            Link(RelationshipKind.Tags, EntityKind.Tag, tags);
            Link(RelationshipKind.Credits, EntityKind.Person, credits);
            return id;

            void Link(RelationshipKind relationship, EntityKind target, Guid[]? targets) {
                for (var index = 0; index < (targets?.Length ?? 0); index++) {
                    Db.EntityRelationshipLinks.Add(new EntityRelationshipLinkRow {
                        EntityId = id, RelationshipCode = relationship.ToCode(), Label = relationship.ToCode(), TargetEntityId = targets![index],
                        TargetKindCode = target.ToCode(), SortOrder = index
                    });
                }
            }
        }

        public void Watched(Guid entity, DateOnly day, double seconds, Guid? someoneElse = null) {
            if (someoneElse is { } other) Db.Users.Add(new UserRow { Id = other, Username = "other", NormalizedUsername = "OTHER", DisplayName = "Other", CreatedAt = Now, UpdatedAt = Now });
            Db.EntityConsumptionDays.Add(new EntityConsumptionDayRow {
                Id = Guid.NewGuid(), EntityId = entity, UserId = someoneElse ?? User.UserId, Kind = ConsumptionActivityKind.Viewing, ActivityDate = day,
                DurationSeconds = seconds, UpdatedAt = Now
            });
        }

        public Task<AssistantToolOutcome> RunAsync(IAssistantTool tool, object arguments) => tool.InvokeAsync(
            JsonSerializer.SerializeToElement(arguments), new AssistantToolContext(Guid.NewGuid(), User.UserId,
                new AssistantRunAuthority(AssistantAutonomyLevel.Investigate, User.IsAdmin, true), true, null, new HashSet<AssistantEgressCategory>()), default);

        public AssistantProposalService Proposals(IAssistantDetailsReader? details = null) => new(_cards, System.Reflection.DispatchProxy.Create<IAssistantRunStore, NoEvents>(),
            new NoSignal(), User, null!, Collections, null!, null!, null!, null!, null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<AssistantProposalService>.Instance,
            collectionItems: Items, details: details, metadata: new EntityMetadataApplyService(Db, new(Path.GetTempPath())));

        public Guid Card(AssistantActionKind action, Guid target, AssistantProposalValues values) {
            var card = new AssistantProposal(Guid.NewGuid(), Guid.NewGuid(), User.UserId, action, "Proposed",
                [new AssistantProposalTarget(target, EntityKind.Movie.ToCode(), "Title", null)], values, AssistantProposalStatus.Pending, null);
            _cards.Items[card.Id] = card;
            return card.Id;
        }

        public async ValueTask DisposeAsync() {
            await Db.DisposeAsync();
            await _database.DisposeAsync();
        }
    }

    private sealed class MemoryProposals : IAssistantProposalStore {
        public Dictionary<Guid, AssistantProposal> Items { get; } = [];
        public Task AddAsync(AssistantProposal proposal, CancellationToken cancellationToken) {
            Items[proposal.Id] = proposal;
            return Task.CompletedTask;
        }
        public Task<AssistantProposal?> GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Items.GetValueOrDefault(id));
        public Task<bool> TransitionAsync(Guid id, AssistantProposalStatus from, AssistantProposalStatus to, string? result, CancellationToken cancellationToken,
            AssistantProposalUndo? undo = null, IReadOnlyList<AssistantProposalTarget>? targets = null) {
            Items[id] = Items[id] with { Status = to, Result = result, Undo = undo ?? Items[id].Undo };
            return Task.FromResult(true);
        }
    }

    /// <summary>Drops the chat events a decision would record.</summary>
    public class NoEvents : System.Reflection.DispatchProxy {
        /// <inheritdoc />
        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? arguments) =>
            method?.Name == nameof(IAssistantRunStore.AppendAsync) ? Task.CompletedTask : throw new NotSupportedException();
    }

    private sealed class NoSignal : IAssistantRunSignal {
        public Task NotifyQueuedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task NotifyChangedAsync(Guid runId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task WaitForQueuedAsync(TimeSpan timeout, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task WaitForChangeAsync(Guid runId, TimeSpan timeout, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
