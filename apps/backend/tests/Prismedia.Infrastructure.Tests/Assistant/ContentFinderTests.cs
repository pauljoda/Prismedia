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

    [Fact]
    public async Task BranchChoicesApplyToMissingTracksWithoutRestartingHeldOrPausedItems() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var admin = TestUserContext.Admin();
        var finder = await ReadyAsync(db, admin);
        var artist = new EntityRow { Id = Guid.NewGuid(), Title = "Sample Artist", KindCode = EntityKind.MusicArtist.ToCode() };
        var album = new EntityRow { Id = Guid.NewGuid(), Title = "Sample Album", ParentEntityId = artist.Id, KindCode = EntityKind.AudioLibrary.ToCode() };
        db.Entities.AddRange(artist, album);
        db.Monitors.Add(new() { Id = Guid.NewGuid(), Kind = EntityKind.MusicArtist, EntityId = artist.Id, Title = artist.Title });
        var tracks = new List<Guid>();
        for (var i = 0; i < 5; i++) {
            var id = Guid.NewGuid();
            tracks.Add(id);
            var a = new AcquisitionRow { Id = Guid.NewGuid(), EntityId = id, Kind = EntityKind.AudioTrack, Title = $"Song {i}",
                Status = AcquisitionStatus.AwaitingSelection, ImportManualReview = i == 1 };
            db.Entities.Add(new() { Id = id, KindCode = a.Kind.ToCode(), ParentEntityId = album.Id, Title = a.Title, IsWanted = true, IsNsfw = i == 3 });
            db.Acquisitions.Add(a);
            db.Monitors.Add(new() { Id = Guid.NewGuid(), EntityId = id, Kind = a.Kind, Title = a.Title, AcquisitionId = a.Id,
                Status = i == 2 ? MonitorStatus.Paused : MonitorStatus.Active, LastSearchedAt = DateTimeOffset.UtcNow });
        }
        await db.SaveChangesAsync();
        Assert.True(await finder.SetScopeAsync(artist.Id, new(false), default));
        Assert.False((await finder.ScopeAsync(tracks[0], default))!.Enabled);
        Assert.Null(await finder.ScopeAsync(tracks[3], default));
        Assert.True(await finder.SetScopeAsync(tracks[4], new(false), default));
        Assert.Equal(1, (await finder.ScopeAsync(album.Id, default))!.Retryable);
        Assert.True(await finder.SetScopeAsync(album.Id, new(true), default));
        Assert.True((await finder.ScopeAsync(tracks[0], default))!.Enabled);
        Assert.False((await finder.ScopeAsync(tracks[4], default))!.Enabled);
        Assert.Equal(tracks[0], await db.Monitors.Where(m => m.Kind == EntityKind.AudioTrack && m.LastSearchedAt == null)
            .Select(m => m.EntityId).SingleAsync());
        await finder.InspectAsync(default);
        var view = await finder.ReadAsync(default);
        Assert.Contains("4 wanted tracks", Assert.Single(view.Inspections).Result);
        Assert.Equal(0, view.CallsToday);
        Assert.Equal(0, await finder.CheckNowAsync(album.Id, default));
        Assert.Null(await finder.CheckNowAsync(artist.Id, default));
        await db.Monitors.ExecuteUpdateAsync(s => s.SetProperty(m => m.LastSearchedAt, DateTimeOffset.UtcNow));
        Assert.Equal(1, await finder.CheckNowAsync(null, default));
        Assert.True((await finder.ScopeAsync(album.Id, default))!.LocalEnabled);
        Assert.True(await finder.SetScopeAsync(album.Id, new(null), default));
        Assert.False((await finder.ScopeAsync(tracks[0], default))!.Enabled);
    }

    [Fact]
    public async Task RecheckCancelledTrackPlacementOnceWithoutOverridingFailedProbesOrPauses() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var finder = await ReadyAsync(db, TestUserContext.Admin());
        var dir = Directory.CreateTempSubdirectory();
        try {
            var album = Guid.NewGuid();
            db.LibraryRoots.Add(new() { Id = Guid.NewGuid(), Path = dir.FullName, ScanAudio = true });
            db.Entities.Add(new() { Id = album, Title = "Album", KindCode = EntityKind.AudioLibrary.ToCode() });
            db.Monitors.Add(new() { Id = Guid.NewGuid(), Title = "Album", Kind = EntityKind.AudioLibrary, EntityId = album });
            await db.SaveChangesAsync();
            await finder.InspectAsync(default);
            var when = DateTimeOffset.UtcNow.AddMinutes(-10);
            await db.Set<ContentInspectionRow>().ExecuteUpdateAsync(s => s.SetProperty(c => c.CheckedAt, when.AddMinutes(-5)));
            db.ChangeTracker.Clear();
            var id = Guid.NewGuid();
            for (var i = 0; i < 4; i++) {
                var track = i == 0 ? id : Guid.NewGuid();
                var path = Path.Combine(dir.FullName, $"{i}.mp3");
                await File.WriteAllBytesAsync(path, [1, 2, 3]);
                db.Entities.Add(new() { Id = track, Title = $"Track {i}", ParentEntityId = album, KindCode = EntityKind.AudioTrack.ToCode() });
                db.EntityFiles.Add(new() { Id = Guid.NewGuid(), EntityId = track, Path = path, SizeBytes = i == 3 ? 4 : 3, CreatedAt = when });
                db.Acquisitions.Add(new() { Id = Guid.NewGuid(), Title = $"Track {i}", EntityId = track, Kind = EntityKind.AudioTrack,
                    Status = AcquisitionStatus.Cancelled, StatusMessage = Infrastructure.Acquisition.AcquisitionReconciliationMessage.FulfilledElsewhere, UpdatedAt = when });
                if (i == 1) db.EntityTechnical.Add(new() { EntityId = track, ProbeFailedAt = when });
                if (i == 2) db.Set<ContentScopeRow>().Add(new() { EntityId = track, Enabled = false });
            }
            await db.SaveChangesAsync();
            await finder.InspectAsync(default);
            await finder.CheckNowAsync(album, default);
            db.ChangeTracker.Clear();
            await finder.InspectAsync(default);
            var queued = await db.JobRuns.SingleAsync();
            Assert.Equal(JobType.ProbeAudio, queued.Type);
            Assert.Equal(id.ToString(), queued.TargetEntityId);
        } finally { dir.Delete(true); }
    }

    [Fact]
    public async Task OnlyArchiveMissingUnboundAudioAfterVerifyingEveryReplacementAndRespectUndo() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var finder = await ReadyAsync(db, TestUserContext.Admin());
        var dir = Directory.CreateTempSubdirectory();
        try {
            var book = Guid.NewGuid();
            var ghost = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            db.LibraryRoots.Add(new() { Id = Guid.NewGuid(), Path = dir.FullName, ScanBooks = true });
            db.Entities.Add(new() { Id = book, Title = "Test book", KindCode = EntityKind.Book.ToCode() });
            db.Monitors.Add(new() { Id = Guid.NewGuid(), Title = "Test book", Kind = EntityKind.Book, EntityId = book, BookRendition = BookRendition.Audiobook });
            db.Acquisitions.Add(new() { Id = Guid.NewGuid(), Title = "Test book", Kind = EntityKind.Book, EntityId = book,
                BookRendition = BookRendition.Audiobook, Status = AcquisitionStatus.Imported });
            for (int i = 0; i < 3; i++) {
                var path = Path.Combine(dir.FullName, $"{i}.mp3");
                var id = i == 0 ? ghost : Guid.NewGuid();
                Guid? file = i == 0 ? null : Guid.NewGuid();
                db.Entities.Add(new() { Id = id, Title = $"Audio {i}", ParentEntityId = book, KindCode = EntityKind.AudioTrack.ToCode() });
                if (file.HasValue) db.EntityFiles.Add(new() { Id = file.Value, EntityId = id, Role = EntityFileRole.Source, Path = path });
                db.MediaSources.Add(new() { Id = Guid.NewGuid(), EntityId = id, EntityFileId = file, Path = path,
                    DurationSeconds = i == 0 ? 2000 : 1000, CreatedAt = now.AddDays(i), SizeBytes = 3 });
                if (i == 1) await File.WriteAllBytesAsync(path, [1, 2, 3]);
            }
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await finder.InspectAsync(default);
            Assert.False(Assert.Single((await finder.ReadAsync(default)).Inspections).CanRestore);
            await File.WriteAllBytesAsync(Path.Combine(dir.FullName, "2.mp3"), [4, 5, 6]);
            await db.Set<ContentInspectionRow>().ExecuteDeleteAsync();
            db.ChangeTracker.Clear();
            await finder.InspectAsync(default);
            db.ChangeTracker.Clear();
            Assert.True(Assert.Single((await finder.ReadAsync(default)).Inspections).CanRestore);
            Assert.True(await finder.RestoreTrackAsync(book, default));
            Assert.False(await finder.RestoreTrackAsync(book, default));
            await db.Set<ContentInspectionRow>().ExecuteUpdateAsync(s => s.SetProperty(c => c.CheckedAt, DateTimeOffset.UnixEpoch));
            db.ChangeTracker.Clear();
            await finder.InspectAsync(default);
            Assert.False((await db.Entities.SingleAsync(e => e.Id == ghost)).IsLibraryArchived);
            Assert.Equal(2, dir.GetFiles().Length);
        } finally { dir.Delete(true); }
    }

    private static async Task<EfContentFinder> ReadyAsync(Prismedia.Infrastructure.Persistence.PrismediaDbContext db, ICurrentUserContext admin) {
        var provider = Guid.NewGuid();
        db.Users.Add(new() { Id = admin.UserId, Username = "admin", NormalizedUsername = "ADMIN", Enabled = true, Role = UserRole.Admin });
        db.AssistantProviders.Add(new() { Id = provider, Name = "Local", Enabled = true, Kind = AssistantProviderKind.OpenAiCompatible,
            EgressJson = System.Text.Json.JsonSerializer.Serialize(new[] { AssistantEgressCategory.Metadata.ToCode() }) });
        db.AssistantModelAssignments.Add(new() { Role = AssistantModelRole.Background, ProviderId = provider, Model = "local" });
        await db.SaveChangesAsync();
        var finder = new EfContentFinder(db, TimeProvider.System, admin, new(db, admin), new EfAssistantAvailability(db, admin),
            new Model(), new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)),
            new Prismedia.Infrastructure.Queue.JobQueueService(db));
        Assert.True(await finder.ConfigureAsync(new(true), default));
        return finder;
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
