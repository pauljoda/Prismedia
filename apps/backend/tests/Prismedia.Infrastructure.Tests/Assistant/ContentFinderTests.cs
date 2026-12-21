using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Prismedia.Application.Security;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Security;
using Prismedia.Application.Acquisition;
using Prismedia.Application.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Assistant;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests.Assistant;

public sealed class ContentFinderTests {
    [Fact]
    public async Task RetriesOnlyVisibleUnsettledMonitorsAndRechecksAfterSearch() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var admin = TestUserContext.Admin();
        var provider = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Users.Add(new() { Id = admin.UserId, Username = "admin", NormalizedUsername = "ADMIN", Enabled = true, Role = UserRole.Admin });
        db.AssistantProviders.Add(new() { Id = provider, Name = "Local", Enabled = true, Kind = AssistantProviderKind.OpenAiCompatible,
            EgressJson = System.Text.Json.JsonSerializer.Serialize(new[] { AssistantEgressCategory.Metadata.ToCode() }) });
        db.AssistantModelAssignments.Add(new() { Role = AssistantModelRole.Background, ProviderId = provider, Model = "local" });
        var book = new EntityRow { Id = Guid.NewGuid(), Title = "The Last Lighthouse", KindCode = EntityKind.Book.ToCode(),
            IsWanted = true, CreatedAt = now, UpdatedAt = now };
        db.Entities.Add(book);
        var input = new AcquisitionSearchInput(Guid.NewGuid(), book.Title, "A. Writer", EntityKind.Book, book.Id, 2020);
        var acquisition = new AcquisitionRow { Id = input.Id, Title = book.Title, EntityId = book.Id, Kind = input.Kind,
            CreatedAt = now, UpdatedAt = now, Status = AcquisitionStatus.Searching };
        db.Acquisitions.Add(acquisition);
        var monitor = new MonitorRow { Id = Guid.NewGuid(), EntityId = book.Id, Title = book.Title, AcquisitionId = input.Id,
            Kind = input.Kind, CreatedAt = now, UpdatedAt = now };
        db.Monitors.Add(monitor);
        await db.SaveChangesAsync();
        var model = new Model();
        var finder = new EfContentFinder(db, TimeProvider.System, admin, new(db, admin), new EfAssistantAvailability(db, admin), model);
        // Exercise the worker boundary. Resolving the user too early permanently binds this scope to system.
        await using var services = new ServiceCollection().AddLogging()
            .AddScoped(_ => database.CreateContext())
            .AddScoped<ISecurityPersistence, EfSecurityPersistence>()
            .AddScoped<CurrentUserContextHolder>()
            .AddScoped<ICurrentUserContext>(sp => {
                var holder = sp.GetRequiredService<CurrentUserContextHolder>();
                if (!holder.IsAuthenticated) holder.SetSystem();
                return holder;
            }).AddScoped<EfEntityLibraryVisibilityFilter>()
            .AddScoped<IAssistantAvailability, EfAssistantAvailability>()
            .AddSingleton<IAssistantModelResolver>(model).AddSingleton(TimeProvider.System)
            .AddScoped<EfContentFinder>().AddSingleton<IContentFinder, ContentFinder>()
            .BuildServiceProvider();
        var worker = services.GetRequiredService<IContentFinder>();
        Task<ContentRetry?> Plan() => worker.PlanAsync(monitor.Id, input, [book.Title], [], default);
        Assert.Null(await Plan());
        Assert.True(await finder.ConfigureAsync(new(true), default));
        book.IsNsfw = true;
        await db.SaveChangesAsync();
        Assert.Null(await Plan());
        book.IsNsfw = false;
        acquisition.Status = AcquisitionStatus.Imported;
        await db.SaveChangesAsync();
        Assert.Null(await Plan());
        acquisition.Status = AcquisitionStatus.Searching;
        db.EntityFiles.Add(new() { Id = Guid.NewGuid(), EntityId = book.Id, Role = EntityFileRole.Source, Path = "/sample.epub" });
        await db.SaveChangesAsync();
        Assert.Null(await Plan());
        db.EntityFiles.Remove(await db.EntityFiles.SingleAsync());
        await db.SaveChangesAsync();
        var retry = Assert.IsType<ContentRetry>(await Plan());
        Assert.NotEqual(book.Title, retry.Query);
        Assert.Null(await Plan());
        Assert.Equal(1, model.Calls);
        monitor.Status = MonitorStatus.Paused;
        await db.SaveChangesAsync();
        Assert.False(await worker.CompleteAsync(retry, new(true, false, 1, 0, null), default));
        book.IsNsfw = true;
        await db.SaveChangesAsync();
        var view = await finder.ReadAsync(default);
        Assert.Empty(view.Recent);
        Assert.Equal(1, view.CallsToday);
    }

    [Fact]
    public async Task ReservesChecksForOtherSeriesAndBacksOffRepeatedMisses() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var admin = TestUserContext.Admin();
        var clock = new Clock();
        var now = clock.GetUtcNow();
        db.Users.Add(new() { Id = admin.UserId, Username = "admin", NormalizedUsername = "ADMIN", Enabled = true, Role = UserRole.Admin });
        db.Set<ContentFinderRow>().Add(new() { UserId = admin.UserId, Enabled = true, Revision = Guid.NewGuid() });
        (MonitorRow Monitor, AcquisitionSearchInput Input) Episode(string series, int number) {
            var id = Guid.NewGuid();
            var input = new AcquisitionSearchInput(Guid.NewGuid(), $"Chapter {number}", null, EntityKind.VideoEpisode, id,
                Series: series, SeasonNumber: 1, EpisodeNumber: number);
            db.Entities.Add(new() { Id = id, Title = input.Title, KindCode = input.Kind.ToCode(),
                IsWanted = true, CreatedAt = now, UpdatedAt = now });
            db.Acquisitions.Add(new() { Id = input.Id, Title = input.Title, EntityId = id, Kind = input.Kind, Series = series,
                CreatedAt = now, UpdatedAt = now, Status = AcquisitionStatus.Searching });
            var monitor = new MonitorRow { Id = Guid.NewGuid(), EntityId = id, Title = input.Title,
                AcquisitionId = input.Id, Kind = input.Kind, CreatedAt = now, UpdatedAt = now };
            db.Monitors.Add(monitor);
            return (monitor, input);
        }
        var items = Enumerable.Range(1, 4).Select(i => Episode("First Series", i)).ToArray();
        var other = Episode("Other Series", 1);
        await db.SaveChangesAsync();
        var model = new Model();
        var finder = new EfContentFinder(db, clock, admin, new(db, admin), new EfAssistantAvailability(db, admin), model);
        Task<ContentRetry?> Plan((MonitorRow Monitor, AcquisitionSearchInput Input) item) =>
            finder.PlanAsync(item.Monitor.Id, item.Input, [], [], default);
        async Task<ContentRetry> Miss((MonitorRow Monitor, AcquisitionSearchInput Input) item) {
            var retry = Assert.IsType<ContentRetry>(await Plan(item));
            Assert.True(await finder.CompleteAsync(retry, new(false, false, 2, 0, ReleaseRejectionReason.TitleMismatch), default));
            return retry;
        }
        var first = await Miss(items[0]);
        await Miss(items[1]);
        await Miss(items[2]);
        Assert.Null(await Plan(items[3]));
        Assert.Equal(3, model.Calls);
        var success = Assert.IsType<ContentRetry>(await Plan(other));
        Assert.True(await finder.CompleteAsync(success, new(true, false, 1, 0, null), default));
        Assert.False(await finder.CompleteAsync(success, new(true, false, 1, 0, null), default));
        (await db.Acquisitions.SingleAsync(a => a.Id == other.Input.Id)).Status = AcquisitionStatus.Imported;
        await db.SaveChangesAsync();
        await Miss(items[3]);
        clock.Advance();
        var second = await Miss(items[0]);
        Assert.NotEqual(first.Query, second.Query);
        clock.Advance();
        Assert.Null(await Plan(items[0]));
        var view = await finder.ReadAsync(default);
        Assert.Equal(6, view.Recent.Count);
        Assert.Contains(view.Recent, a => a.Result.Contains("Acquisition imported"));
        Assert.Contains(view.Recent, a => a.Result.Contains("2 new releases"));
        clock.Advance();
        Assert.NotNull(await Plan(items[0]));
    }

    private sealed class Clock : TimeProvider {
        private DateTimeOffset now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance() => now = now.AddDays(1);
    }

    private sealed class Model : IAssistantModelResolver, IAssistantChatModel {
        public int Calls;
        public Task<ResolvedAssistantModel?> ResolveAsync(AssistantModelRole role, CancellationToken token) =>
            Task.FromResult<ResolvedAssistantModel?>(new(new(Guid.NewGuid(), "Local", AssistantProviderKind.OpenAiCompatible,
                "local", new HashSet<AssistantEgressCategory> { AssistantEgressCategory.Metadata }), this));
        public Task<ResolvedAssistantModel?> ResolveAsync(AssistantModelRole role, AssistantModelSelection selection,
            CancellationToken token) => throw new NotSupportedException();
        public async IAsyncEnumerable<AssistantModelUpdate> StreamAsync(AssistantModelRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token) {
            await Task.Yield();
            Calls++;
            yield return new AssistantTextDelta("1");
        }
    }
}
