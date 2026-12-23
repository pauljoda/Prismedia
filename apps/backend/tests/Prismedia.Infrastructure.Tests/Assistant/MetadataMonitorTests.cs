using Microsoft.EntityFrameworkCore;
using Prismedia.Contracts.Assistant;
using Prismedia.Infrastructure.Media.Processing;
using SkiaSharp;
using Prismedia.Application.Assistant;
using Prismedia.Application.Plugins;
using Prismedia.Contracts.Plugins;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Assistant;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Plugins;
using Prismedia.Infrastructure.Settings;

namespace Prismedia.Infrastructure.Tests.Assistant;

public sealed class MetadataMonitorTests {
    private static readonly Dictionary<string, string> Ids = new() { ["catalog"] = "23" };
    private const string Name = "Lost at sea";
    private const string Synopsis = "Ancient treasure beneath a lighthouse. Sailors rescue islanders.";
    private static readonly EntitySearchCandidate Match = new(Ids, Name, null, Synopsis, null, null);
    private static readonly DialogueLine[] Lines = [new(60, "private phrase ancient treasure"), new(120, "lighthouse sailors rescue")];

    [Fact]
    public async Task VerifiedSeriesWithEpisodesComesBeforeEpisodeGapsAndCanBeUndone() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var admin = TestUserContext.Admin();
        var provider = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Users.Add(new() { Id = admin.UserId, Username = "admin", NormalizedUsername = "ADMIN", Enabled = true, Role = UserRole.Admin });
        db.AssistantProviders.Add(new() { Id = provider, Name = "Local", Enabled = true, Kind = AssistantProviderKind.OpenAiCompatible,
            EgressJson = System.Text.Json.JsonSerializer.Serialize(new[] { AssistantEgressCategory.Metadata.ToCode() }) });
        db.AssistantModelAssignments.Add(new() { Role = AssistantModelRole.Background, ProviderId = provider, Model = "local" });
        var series = Guid.NewGuid();
        var child = Guid.NewGuid();
        db.Entities.Add(new() { Id = series, Title = Name, KindCode = EntityKind.VideoSeries.ToCode(), CreatedAt = now, UpdatedAt = now });
        db.Entities.Add(new() { Id = child, Title = "Pilot", ParentEntityId = series, KindCode = EntityKind.VideoEpisode.ToCode(),
            CreatedAt = now, UpdatedAt = now, AutoIdentifyAttempts = 4 });
        db.EntityFiles.Add(new() { Id = Guid.NewGuid(), EntityId = child, Role = EntityFileRole.Source, Path = "/pilot.mkv" });
        db.EntityExternalIds.Add(new() { Id = Guid.NewGuid(), EntityId = series, Provider = "catalog", Value = "23" });
        await db.SaveChangesAsync();
        var model = new FakeModel();
        var monitor = new EfMetadataMonitor(db, TimeProvider.System, admin, new(db, admin),
            new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)), new EfAssistantAvailability(db, admin),
            model, new EfIdentifyTargetEligibilityService(db), new Plugin { Series = series }, new(new EfSettingsPersistence(db)));
        Assert.True(await monitor.ConfigureAsync(new(true), default));
        await monitor.ReviewAsync((await monitor.ClaimAsync(default))!, default);
        var review = Assert.Single((await monitor.ReadAsync(false, 0, true, default)).Reviews);
        Assert.Equal(series, review.EntityId);
        Assert.True(await db.Entities.AsNoTracking().AnyAsync(e => e.Id == series && e.IsOrganized));
        Assert.Equal(Synopsis, review.Description);
        Assert.Equal(0, model.Count);
        Assert.True(await monitor.UndoAsync(review.Id, false, default));
        Assert.False(await db.Entities.AsNoTracking().AnyAsync(e => e.Id == series && e.IsOrganized));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(2, false, false)]
    public async Task EpisodeWithVerifiedSeriesAndSynopsisStillRequiresExactNumbering(int episodeNumber, bool expected,
        bool supportsSeries = true) {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var admin = TestUserContext.Admin();
        var provider = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Users.Add(new() { Id = admin.UserId, Username = "admin", NormalizedUsername = "ADMIN", Enabled = true, Role = UserRole.Admin });
        db.AssistantProviders.Add(new() { Id = provider, Name = "Local", Enabled = true, Kind = AssistantProviderKind.OpenAiCompatible,
            EgressJson = System.Text.Json.JsonSerializer.Serialize(new[] { AssistantEgressCategory.Metadata.ToCode() }) });
        db.AssistantModelAssignments.Add(new() { Role = AssistantModelRole.Background, ProviderId = provider, Model = "local" });
        var series = Guid.NewGuid();
        var child = Guid.NewGuid();
        db.Entities.Add(new() { Id = series, Title = "Island Stories", KindCode = EntityKind.VideoSeries.ToCode(), CreatedAt = now, UpdatedAt = now });
        db.Entities.Add(new() { Id = child, Title = Name, ParentEntityId = series, KindCode = EntityKind.VideoEpisode.ToCode(),
            CreatedAt = now, UpdatedAt = now });
        db.EntityFiles.Add(new() { Id = Guid.NewGuid(), EntityId = child, Role = EntityFileRole.Source, Path = "/pilot.mkv" });
        db.EntityExternalIds.Add(new() { Id = Guid.NewGuid(), EntityId = series, Provider = "catalog", Value = "31" });
        db.EntityDescriptions.Add(new() { EntityId = child, Value = Synopsis, UpdatedAt = now });
        db.EntityPositions.Add(new() { EntityId = child, Code = EntityPositionCodes.Season, Value = 1 });
        db.EntityPositions.Add(new() { EntityId = child, Code = EntityPositionCodes.Episode, Value = episodeNumber });
        await db.SaveChangesAsync();
        var model = new FakeModel();
        var monitor = new EfMetadataMonitor(db, TimeProvider.System, admin, new(db, admin),
            new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)), new EfAssistantAvailability(db, admin),
            model, new EfIdentifyTargetEligibilityService(db), new Plugin { Direct = true }, new(new EfSettingsPersistence(db)), router: new Router(supportsSeries));
        Assert.True(await monitor.ConfigureAsync(new(true, Coverage: new(EpisodeIds: true)), default));
        await monitor.ReviewAsync((await monitor.ClaimAsync(default))!, default);
        Assert.Equal(expected, await db.EntityExternalIds.AnyAsync(x => x.EntityId == child));
        Assert.Equal(0, model.Count);
    }

    [Fact]
    public void ConflictsAndTiesOverrideTheModelAndDialogueRequiresExplicitEgress() {
        var facts = new MetadataFacts(Name, [], null, null, 2001, 1, 2, true, null, Ids, Lines);
        var signal = MetadataMatch.Evaluate(facts, Match);
        Assert.True(signal.Identity);
        Assert.False(MetadataMatch.Unique(facts, [signal, signal], 1));
        Assert.False(MetadataMatch.Evaluate(facts, Match with { Year = 2002 }).Strong(true));
        Assert.False(MetadataMatch.Evaluate(facts, Match with { ExternalIds = new Dictionary<string, string> { ["catalog"] = "42" } }).Strong(true));
        string Prompt(bool allow) => Assert.IsType<AssistantUserMessage>(Assert.Single(MetadataMatch.Prompt(facts, [Match], [signal], allow).Messages)).Text;
        Assert.DoesNotContain("private phrase", Prompt(false));
        Assert.Contains("private phrase", Prompt(true));
        Assert.False(MetadataMatch.Evaluate(facts with { Ids = new Dictionary<string, string>(), Dialogue = [] }, Match).Strong(true));
        var unnamed = facts with { Ids = new Dictionary<string, string>(), Title = "Episode 2", Dialogue = [.. Lines, new(180, "islanders signal beacon")] };
        Assert.False(MetadataMatch.Evaluate(unnamed, Match).Strong(true));
        Assert.True(MetadataMatch.Evaluate(unnamed, Match with { Overview = Synopsis + " Signal beacon" }).Strong(true));
    }

    [Fact]
    public async Task ArtworkRequiresPublicHttpsAndDecodableImageData() {
        using var folder = new TempCache();
        using var transport = new HttpClient(new PosterFixture());
        var artwork = new MonitorArtwork(new AssetPathService(folder.Path), transport);
        foreach (var url in new[] { "http://example.org/cover", "https://localhost/cover",
            "https://example.org:8443/cover", "https://user@example.org/cover" })
            Assert.Null(await artwork.FetchAsync(url, EntityFileRole.Poster, default));
        Assert.False(MonitorArtwork.IsPublic(System.Net.IPAddress.Loopback));
        Assert.False(MonitorArtwork.IsPublic(System.Net.IPAddress.IPv6Loopback));
        Assert.False(MonitorArtwork.IsPublic(new System.Net.IPAddress([169, 254, 1, 1])));
        Assert.False(MonitorArtwork.IsPublic(new System.Net.IPAddress([172, 16, 1, 1])));
        Assert.Null(MonitorArtwork.Normalize("<html>Not an image</html>"u8.ToArray(), EntityFileRole.Cover));
        ImageCandidate Candidate(string name, int rank) => new(MediaImageKind.Poster.ToCode(), $"https://example.invalid/{name}",
            "fixture", rank, null, 1000, 1500);
        var chosen = await artwork.RankAsync(EntityKind.Movie, [Candidate("flat", 100), Candidate("small", 90), Candidate("large", 1)], default);
        Assert.Equal([600, 300], chosen.Select(i => i.Width));
        var padded = await artwork.RankAsync(EntityKind.Movie, [Candidate("padded", 99), Candidate("small", 1), Candidate("duplicate", 2)], default);
        Assert.Equal([300, 800], padded.Select(i => i.Width));
        Assert.True(padded[1].Padded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FollowsIdentifyEvenWhenOffAndOnlyUndoesItsOwnUnchangedValues(bool ambiguous) {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var admin = TestUserContext.Admin();
        var provider = Guid.NewGuid();
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Users.Add(new() { Id = admin.UserId, Username = "admin", NormalizedUsername = "ADMIN", Enabled = true, Role = UserRole.Admin });
        db.AssistantProviders.Add(new() { Id = provider, Name = "Local", Enabled = true, Kind = AssistantProviderKind.OpenAiCompatible,
            EgressJson = System.Text.Json.JsonSerializer.Serialize(new[] { AssistantEgressCategory.Metadata.ToCode() }) });
        db.AssistantModelAssignments.Add(new() { Role = AssistantModelRole.Background, ProviderId = provider, Model = "local" });
        db.AppSettings.Add(new() { Key = Application.Settings.AppSettings.AutoIdentify.Enabled.Key, ValueJson = "false" });
        var parent = Guid.NewGuid();
        db.Entities.Add(new() { Id = parent, Title = "Island Stories", KindCode = EntityKind.VideoSeries.ToCode(), CreatedAt = now, UpdatedAt = now });
        db.Entities.Add(new() { Id = id, Title = Name, ParentEntityId = parent, KindCode = EntityKind.VideoEpisode.ToCode(), CreatedAt = now, UpdatedAt = now });
        foreach (var name in new[] { "First Actor", "Same Name", "Same Name" })
            db.Entities.Add(new() { Id = Guid.NewGuid(), Title = name, KindCode = EntityKind.Person.ToCode(), CreatedAt = now, UpdatedAt = now });
        db.EntityFiles.Add(new() { Id = Guid.NewGuid(), EntityId = id, Role = EntityFileRole.Source, Path = "/sample.mkv" });
        db.EntityPositions.Add(new() { EntityId = id, Code = EntityPositionCodes.Season, Value = 1 });
        db.EntityPositions.Add(new() { EntityId = id, Code = EntityPositionCodes.Episode, Value = 2 });
        db.EntityMetadataFields.Add(new() { EntityId = id, Field = MetadataPatchField.Classification, IsLocked = true, IsCleared = true });
        foreach (var (kind, name) in new[] { (EntityKind.Tag, "Adventure"), (EntityKind.Studio, "Harbor Films"),
            (EntityKind.Studio, "Another Studio"), (EntityKind.Tag, "Duplicate"), (EntityKind.Tag, "Duplicate") })
            db.Entities.Add(new() { Id = Guid.NewGuid(), Title = name, KindCode = kind.ToCode(), CreatedAt = now, UpdatedAt = now });
        var collectionId = Guid.NewGuid();
        db.Entities.Add(new() { Id = collectionId, Title = "Adventure", KindCode = EntityKind.Collection.ToCode(), CreatedAt = now, UpdatedAt = now });
        db.CollectionDetails.Add(new() { EntityId = collectionId, OwnerUserId = admin.UserId });
        var subtitleId = Guid.NewGuid();
        db.EntitySubtitles.Add(new() { Id = subtitleId, EntityId = id, Language = "en", Format = "vtt", SourceKey = subtitleId.ToString(),
            StoragePath = "/sample.vtt", SourceFormat = "srt", CreatedAt = now });
        db.SubtitleCueIndexes.Add(new() { EntityId = id, SubtitleId = subtitleId, CueCount = Lines.Length, IndexedAt = now });
        foreach (var line in Lines) db.SubtitleCues.Add(new() { EntityId = id, SubtitleId = subtitleId, StartSeconds = line.Seconds,
            EndSeconds = line.Seconds + 3, Text = line.Text, Language = "en", Ordinal = (int)line.Seconds });
        var job = new JobRunRow { Id = Guid.NewGuid(), Type = JobType.AutoIdentify, Status = JobRunStatus.Running };
        db.JobRuns.Add(job);
        await db.SaveChangesAsync();
        using var folder = new TempCache();
        using var transport = new HttpClient(new PosterFixture());
        var model = new FakeModel();
        var plugin = new Plugin();
        var monitor = new EfMetadataMonitor(db, TimeProvider.System, admin, new(db, admin),
            new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)), new EfAssistantAvailability(db, admin),
            model, new EfIdentifyTargetEligibilityService(db), plugin, new(new EfSettingsPersistence(db)),
            router: new Router(), artwork: new MonitorArtwork(new AssetPathService(folder.Path), transport));
        Assert.True(await monitor.ConfigureAsync(new(true), default));
        Assert.Null(await monitor.ClaimAsync(default));
        var graph = new JobGraphRow { Id = Guid.NewGuid(), RootRunId = job.Id, Origin = JobGraphOrigin.Background,
            DisplayName = "Identify", CreatedAt = now, UpdatedAt = now };
        db.JobGraphs.Add(graph);
        job.GraphId = graph.Id;
        job.Status = JobRunStatus.Queued;
        await db.SaveChangesAsync();
        Assert.Null(await monitor.ClaimAsync(default));
        // A stale child can survive cancellation, but the queue can never dispatch it.
        graph.Status = JobGraphStatus.Cancelled;
        graph.CancellationRequested = true;
        graph.FinishedAt = now;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var lease = Assert.IsType<MetadataLease>(await monitor.ClaimAsync(default));
        Assert.Null(await monitor.ClaimAsync(default));
        Assert.False(await monitor.CheckNowAsync(false, default));
        await monitor.ReviewAsync(lease, default);
        Assert.True(await monitor.CheckNowAsync(false, default));
        db.ChangeTracker.Clear();
        var view = await monitor.ReadAsync(false, 0, false, default);
        var review = Assert.Single(view.Reviews);
        Assert.True(review.Description == Synopsis, review.Reason);
        Assert.Null(review.Classification);
        Assert.False(review.SentExcerpts);
        Assert.Equal(1, view.Calls);
        Assert.Equal(1, model.Count);
        Assert.Equal(Synopsis, (await db.EntityDescriptions.SingleAsync()).Value);
        Assert.Empty(await db.EntityClassifications.ToArrayAsync());
        Assert.Empty(review.Additions);
        Assert.Empty(await db.EntityDates.ToArrayAsync());
        Assert.Empty(await db.EntityExternalIds.ToArrayAsync());
        plugin.Ambiguous = ambiguous;
        var expanded = new MetadataCoverage(Dates: true, Credits: true, Artwork: true, EpisodeIds: true,
            Genres: true, Studios: true, Collections: ambiguous);
        Assert.True(await monitor.ConfigureAsync(new(true, Coverage: expanded), default));
        await monitor.ReviewAsync((await monitor.ClaimAsync(default))!, default);
        db.ChangeTracker.Clear();
        if (ambiguous) {
            var queue = await monitor.ReadAsync(false, 0, false, default, true, "Lost");
            var held = Assert.Single(queue.Reviews);
            Assert.Equal(2, held.Options.Count);
            Assert.Equal(1, model.Count);
            Assert.True(await monitor.DismissAsync(held.Id, true, false, default));
            Assert.Empty((await monitor.ReadAsync(false, 0, false, default, true)).Reviews);
            Assert.True(await monitor.DismissAsync(held.Id, false, false, default));
            Assert.True(await monitor.RecheckAsync(held.Id, false, default));
            await monitor.ReviewAsync((await monitor.ClaimAsync(default))!, default);
            var next = Assert.Single((await monitor.ReadAsync(false, 0, false, default, true)).Reviews);
            Assert.NotEqual(held.Id, next.Id);
            held = next;
            var choice = new MetadataSelection(held.Options[1].Id);
            Assert.Null(await monitor.SelectAsync(held.Id, new(Guid.NewGuid()), false, default));
            var preview = Assert.IsType<MetadataPreview>(await monitor.SelectAsync(held.Id, choice, false, default));
            Assert.Equal(6, preview.Fields.Count);
            Assert.NotNull(preview.ArtworkPreview);
            Assert.False(await db.EntityDates.AnyAsync());
            Assert.False(await db.EntityRelationshipLinks.AnyAsync());
            Assert.Empty(Directory.EnumerateFiles(folder.Path, "*", SearchOption.AllDirectories));
            var confirm = choice with { Revision = preview.Revision };
            plugin.Studio = "Another Studio";
            Assert.Null(await monitor.SelectAsync(held.Id, confirm, false, default));
            Assert.False(await db.EntityRelationshipLinks.AnyAsync());
            plugin.Studio = "Harbor Films";
            Assert.NotNull(await monitor.SelectAsync(held.Id, confirm, false, default));
            Assert.Null(await monitor.SelectAsync(held.Id, confirm, false, default));
        }
        var history = await monitor.ReadAsync(false, 0, true, default);
        Assert.Equal(expanded, history.Coverage);
        var change = Assert.Single(history.Reviews, r => r.Id != review.Id);
        Assert.Null(change.Description);
        Assert.Equal(6, change.Additions.Count);
        Assert.Contains(change.Additions, field => field.Value == "Adventure");
        Assert.Contains(change.Additions, field => field.Value == "Harbor Films");
        if (!ambiguous) {
            Assert.Equal(0, history.PendingCount);
            Assert.True(await monitor.ConfigureAsync(new(true, Coverage: expanded with { Collections = true }), default));
            var calls = plugin.Lookups;
            await monitor.ReviewAsync((await monitor.ClaimAsync(default))!, default);
            db.ChangeTracker.Clear();
            Assert.Equal(calls, plugin.Lookups);
            history = await monitor.ReadAsync(false, 0, true, default);
        }
        Assert.Equal(1, history.PendingCount);
        var suggestion = Assert.Single((await monitor.ReadAsync(false, 0, false, default, true)).Reviews);
        Assert.True(suggestion.IsCollection);
        var selected = new MetadataSelection(Assert.Single(suggestion.Options).Id);
        var proposed = Assert.IsType<MetadataPreview>(await monitor.SelectAsync(suggestion.Id, selected, false, default));
        Assert.Empty(await db.CollectionItemDetails.ToArrayAsync());
        Assert.NotNull(await monitor.SelectAsync(suggestion.Id, selected with { Revision = proposed.Revision }, false, default));
        Assert.Equal(id, (await db.CollectionItemDetails.SingleAsync()).ItemEntityId);
        var membership = await db.CollectionItemDetails.SingleAsync();
        await db.CollectionItemDetails.ExecuteUpdateAsync(set => set.SetProperty(i => i.SortOrder, membership.SortOrder + 1));
        Assert.False(await monitor.UndoAsync(suggestion.Id, false, default));
        await db.CollectionItemDetails.ExecuteUpdateAsync(set => set.SetProperty(i => i.SortOrder, membership.SortOrder));
        Assert.True(await monitor.UndoAsync(suggestion.Id, false, default));
        Assert.Empty(await db.CollectionItemDetails.ToArrayAsync());
        Assert.NotNull(change.ArtworkPath);
        Assert.Contains(change.Additions, field => field.Value.Contains("First Actor") && !field.Value.Contains("Same Name"));
        Assert.Equal(3, await db.EntityRelationshipLinks.CountAsync());
        var tags = db.EntityRelationshipLinks.Where(link => link.RelationshipCode == RelationshipKind.Tags.ToCode());
        await tags.ExecuteUpdateAsync(set => set.SetProperty(link => link.SortOrder, 10));
        Assert.False(await monitor.UndoAsync(change.Id, false, default));
        Assert.Equal(3, await db.EntityRelationshipLinks.CountAsync());
        await tags.ExecuteUpdateAsync(set => set.SetProperty(link => link.SortOrder, 0));
        var air = await db.EntityDates.SingleAsync();
        Assert.Equal("2001-02", air.Value);
        Assert.Equal(DatePrecision.Month.ToCode(), air.Precision);
        Assert.Equal("23", (await db.EntityExternalIds.SingleAsync()).Value);
        var poster = await db.EntityFiles.SingleAsync(f => f.Role == EntityFileRole.Poster);
        var file = new AssetPathService(folder.Path).ResolveAssetDiskPath(poster.Path)!;
        var bytes = await File.ReadAllBytesAsync(file);
        Assert.Equal(0xff, bytes[0]);
        var changed = bytes.ToArray();
        changed[^1] ^= 1;
        await File.WriteAllBytesAsync(file, changed);
        Assert.False(await monitor.UndoAsync(change.Id, false, default));
        Assert.NotNull(await db.EntityDates.SingleAsync());
        await File.WriteAllBytesAsync(file, bytes);
        await db.EntityDates.ExecuteUpdateAsync(set => set.SetProperty(d => d.Value, "1999"));
        Assert.False(await monitor.UndoAsync(change.Id, false, default));
        await db.EntityDates.ExecuteUpdateAsync(set => set.SetProperty(d => d.Value, air.Value));
        Assert.True(await monitor.UndoAsync(change.Id, false, default));
        Assert.False(File.Exists(file));
        Assert.Null((await monitor.ReadAsync(false, 0, true, default)).Reviews.Single(r => r.Id == change.Id).ArtworkPath);
        Assert.Empty(await db.EntityDates.ToArrayAsync());
        Assert.Empty(await db.EntityRelationshipLinks.ToArrayAsync());
        Assert.Empty(await db.EntityExternalIds.ToArrayAsync());
        Assert.Equal(3, await db.Entities.CountAsync(e => e.KindCode == EntityKind.Person.ToCode()));
        Assert.Equal(Synopsis, (await db.EntityDescriptions.SingleAsync()).Value);
        await db.EntityDescriptions.ExecuteUpdateAsync(set => set.SetProperty(d => d.Value, "User edit"));
        Assert.False(await monitor.UndoAsync(review.Id, false, default));
        db.ChangeTracker.Clear();
        await db.EntityDescriptions.ExecuteUpdateAsync(set => set.SetProperty(d => d.Value, Synopsis));
        Assert.True(await monitor.UndoAsync(review.Id, false, default));
        Assert.Empty(await db.EntityDescriptions.ToArrayAsync());
        Assert.False(await monitor.UndoAsync(review.Id, false, default));
        await monitor.ReviewAsync((await monitor.ClaimAsync(default))!, default);
        Assert.Equal(ambiguous ? 1 : 2, model.Count);
        Assert.True(await monitor.ConfigureAsync(new(false), default));
        Assert.Null(await monitor.ClaimAsync(default));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task VisionChecksOnlyApprovedThumbnailsAndHoldsUnverifiedArtSeparately(bool cleanAlternative, bool revoke, bool exhausted) {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var admin = TestUserContext.Admin();
        var provider = Guid.NewGuid();
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Users.Add(new() { Id = admin.UserId, Username = "admin", NormalizedUsername = "ADMIN", Enabled = true, Role = UserRole.Admin });
        db.AssistantProviders.Add(new() { Id = provider, Name = "Local", Enabled = true, Kind = AssistantProviderKind.OpenAiCompatible,
            EgressJson = System.Text.Json.JsonSerializer.Serialize(new[] { AssistantEgressCategory.Metadata.ToCode() }) });
        db.AssistantModelAssignments.Add(new() { Role = AssistantModelRole.Background, ProviderId = provider, Model = "local" });
        var parent = Guid.NewGuid();
        db.Entities.Add(new() { Id = parent, Title = "Island Stories", KindCode = EntityKind.VideoSeries.ToCode(), CreatedAt = now, UpdatedAt = now });
        db.Entities.Add(new() { Id = id, Title = Name, ParentEntityId = parent, KindCode = EntityKind.VideoEpisode.ToCode(), CreatedAt = now, UpdatedAt = now });
        db.EntityFiles.Add(new() { Id = Guid.NewGuid(), EntityId = id, Role = EntityFileRole.Source, Path = "/sample.mkv" });
        db.EntityPositions.Add(new() { EntityId = id, Code = EntityPositionCodes.Season, Value = 1 });
        db.EntityPositions.Add(new() { EntityId = id, Code = EntityPositionCodes.Episode, Value = 2 });
        db.EntityExternalIds.Add(new() { Id = Guid.NewGuid(), EntityId = id, Provider = Ids.Single().Key, Value = Ids.Single().Value });
        await db.SaveChangesAsync();
        using var folder = new TempCache();
        using var transport = new HttpClient(new PosterFixture());
        var model = new FakeModel { CleanAlternative = cleanAlternative };
        var plugin = new Plugin { MoreArt = true };
        var monitor = new EfMetadataMonitor(db, TimeProvider.System, admin, new(db, admin),
            new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)), new EfAssistantAvailability(db, admin),
            model, new EfIdentifyTargetEligibilityService(db), plugin, new(new EfSettingsPersistence(db)),
            artwork: new MonitorArtwork(new AssetPathService(folder.Path), transport));
        var request = new MetadataMonitorRequest(true, Coverage: new(Artwork: true, Vision: true));
        Assert.False(await monitor.ConfigureAsync(request, default));
        model.AllowImages = true;
        Assert.True(await monitor.ConfigureAsync(request, default));
        model.AllowImages = !revoke;
        if (exhausted) await db.MetadataMonitors.ExecuteUpdateAsync(set => set.SetProperty(r => r.Calls, 25)
            .SetProperty(r => r.Day, new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero)));
        await monitor.ReviewAsync((await monitor.ClaimAsync(default))!, default);
        db.ChangeTracker.Clear();
        var view = await monitor.ReadAsync(false, 0, false, default);
        Assert.Equal(exhausted ? 25 : revoke ? 0 : 1, view.Calls);
        Assert.Equal(exhausted || revoke ? 0 : 1, model.Count);
        if (!exhausted && !revoke) {
            var sent = Assert.IsType<AssistantArtworkMessage>(Assert.Single(model.Request!.Messages));
            Assert.Empty(model.Request.Tools);
            Assert.DoesNotContain("https", sent.Text);
            Assert.DoesNotContain("sample.mkv", sent.Text);
            Assert.DoesNotContain(Synopsis, sent.Text);
            Assert.Equal(2, sent.Thumbnails.Count);
            using var large = SKBitmap.Decode(sent.Thumbnails[0]);
            Assert.Equal(512, large.Height);
        }
        Assert.Equal(Synopsis, (await db.EntityDescriptions.SingleAsync()).Value);
        if (cleanAlternative) {
            var automatic = Assert.Single(view.Reviews);
            Assert.Equal(0, view.PendingCount);
            Assert.Contains("edition", automatic.Reason);
            Assert.Contains(automatic.Additions, a => a.Value == "300 × 450");
            Assert.NotNull(automatic.ArtworkPath);
            return;
        }
        Assert.Equal(1, view.PendingCount);
        var held = Assert.Single((await monitor.ReadAsync(false, 0, false, default, true)).Reviews);
        Assert.Equal(2, held.Options.Count);
        Assert.All(held.Options, option => Assert.NotNull(option.ArtworkThumbnail));
        Assert.Empty(await db.EntityFiles.Where(f => f.Role == EntityFileRole.Poster).ToArrayAsync());
        if (exhausted || revoke) return;
        Assert.Contains("edition", held.Options[0].Evidence);
        Assert.Contains("watermark", held.Options[1].Evidence);
        var selection = new MetadataSelection(held.Options[0].Id);
        var preview = Assert.IsType<MetadataPreview>(await monitor.SelectAsync(held.Id, selection, false, default));
        Assert.Equal("600 × 900", Assert.Single(preview.Fields).Value);
        var confirm = selection with { Revision = preview.Revision };
        plugin.MoreArt = false;
        Assert.Null(await monitor.SelectAsync(held.Id, confirm, false, default));
        plugin.MoreArt = true;
        Assert.NotNull(await monitor.SelectAsync(held.Id, confirm, false, default));
        Assert.Null(await monitor.SelectAsync(held.Id, confirm, false, default));
        Assert.Equal(1, model.Count);
        Assert.Equal(0, (await monitor.ReadAsync(false, 0, false, default)).PendingCount);
        Assert.True(await monitor.UndoAsync(held.Id, false, default));
        Assert.Equal(Synopsis, (await db.EntityDescriptions.SingleAsync()).Value);
        Assert.False(await db.EntityFiles.AnyAsync(f => f.Role == EntityFileRole.Poster));
    }

    [Fact]
    public async Task VisionAbstainsOnPartialRepliesAndChecksVisibleIdentityIndependently() {
        var model = new FakeModel { AllowImages = true };
        var vision = (await model.ResolveAsync(AssistantModelRole.Vision, default))!;
        var target = new ArtworkTarget(Name, [], null, 2001, 1, 2);
        Task<ArtworkVerdict[]?> Check() => ArtworkAssessment.InspectAsync(vision, target, [[1]], default);
        foreach (var answer in new[] { "yes", "[]", "[null]", """[{"Number":1,"Title":"Lost at sea"}]""" }) {
            model.Response = answer;
            Assert.Null(await Check());
        }
        var observed = new { Number = 1, Title = "Lost at Sea!", Year = 2001, Season = 1, Episode = 2, Edition = "",
            WrongSubject = false, Watermark = false, Cropped = false, Placeholder = false, Uncertain = false };
        foreach (var item in new[] { observed, observed with { Title = "Lost at sea 2" }, observed with { Year = 2004 },
            observed with { Season = 3 }, observed with { Cropped = true }, observed with { Uncertain = true } }) {
            model.Response = System.Text.Json.JsonSerializer.Serialize(new[] { item });
            Assert.Equal(item == observed, Assert.Single((await Check())!).Suitable);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FramesNeedIndependentApprovalAndCorroborationForMisnamedEpisodes(bool ambiguous) {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var admin = TestUserContext.Admin();
        var provider = Guid.NewGuid();
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Users.Add(new() { Id = admin.UserId, Username = "admin", NormalizedUsername = "ADMIN", Enabled = true, Role = UserRole.Admin });
        db.AssistantProviders.Add(new() { Id = provider, Name = "Local", Enabled = true, Kind = AssistantProviderKind.OpenAiCompatible,
            EgressJson = System.Text.Json.JsonSerializer.Serialize(new[] { AssistantEgressCategory.Metadata.ToCode() }) });
        db.AssistantModelAssignments.Add(new() { Role = AssistantModelRole.Background, ProviderId = provider, Model = "local" });
        db.AppSettings.Add(new() { Key = Application.Settings.AppSettings.AutoIdentify.Enabled.Key, ValueJson = "false" });
        var parent = Guid.NewGuid();
        db.Entities.Add(new() { Id = parent, Title = "Island Stories", KindCode = EntityKind.VideoSeries.ToCode(), CreatedAt = now, UpdatedAt = now });
        db.Entities.Add(new() { Id = id, Title = "Disc 3", ParentEntityId = parent, KindCode = EntityKind.VideoEpisode.ToCode(), CreatedAt = now, UpdatedAt = now });
        db.EntityPositions.Add(new() { EntityId = id, Code = EntityPositionCodes.Season, Value = 1 });
        db.EntityPositions.Add(new() { EntityId = id, Code = EntityPositionCodes.Episode, Value = 2 });
        var subtitleId = Guid.NewGuid();
        db.EntitySubtitles.Add(new() { Id = subtitleId, EntityId = id, Language = "en", Format = "vtt", SourceKey = subtitleId.ToString(),
            StoragePath = "/sample.vtt", SourceFormat = "srt", CreatedAt = now });
        db.SubtitleCueIndexes.Add(new() { EntityId = id, SubtitleId = subtitleId, CueCount = Lines.Length, IndexedAt = now });
        foreach (var line in Lines) db.SubtitleCues.Add(new() { EntityId = id, SubtitleId = subtitleId, StartSeconds = line.Seconds,
            EndSeconds = line.Seconds + 3, Text = line.Text, Language = "en", Ordinal = (int)line.Seconds });
        using var folder = new TempCache();
        var path = Path.Combine(folder.Path, "private-title.mkv");
        var process = new Infrastructure.Processes.ProcessExecutor();
        var video = await process.RunAsync("ffmpeg", ["-nostdin", "-v", "error", "-f", "lavfi", "-i",
            "testsrc2=size=320x180:rate=4", "-t", "12", "-threads", "1", "-c:v", "ffv1", path], null, default);
        Assert.True(video.ExitCode == 0, video.StandardError);
        var root = Guid.NewGuid();
        var source = Guid.NewGuid();
        var file = Guid.NewGuid();
        db.LibraryRoots.Add(new() { Id = root, Path = folder.Path, Label = "Fixture" });
        db.EntityLibraryRoots.Add(new() { EntityId = parent, LibraryRootId = root });
        db.EntityFiles.Add(new() { Id = file, EntityId = id, Path = path, SizeBytes = new FileInfo(path).Length });
        db.MediaSources.Add(new() { Id = source, EntityId = id, EntityFileId = file, Path = path, DurationSeconds = 12 });
        db.MediaStreams.Add(new() { Id = Guid.NewGuid(), EntityId = id, MediaSourceId = source, Type = StreamKind.Video.ToCode() });
        await db.SaveChangesAsync();
        var model = new FakeModel { AllowImages = true };
        var sampler = new VideoFrameSampler(db, process, new());
        var monitor = new EfMetadataMonitor(db, TimeProvider.System, admin, new(db, admin),
            new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)), new EfAssistantAvailability(db, admin),
            model, new EfIdentifyTargetEligibilityService(db), new Plugin { Ambiguous = ambiguous },
            new(new EfSettingsPersistence(db)), sampler: sampler);
        var request = new MetadataMonitorRequest(true, Coverage: new(Frames: true));
        Assert.False(await monitor.ConfigureAsync(request, default));
        model.AllowImages = false;
        Assert.True(await monitor.ConfigureAsync(new(true), default));
        await monitor.ReviewAsync((await monitor.ClaimAsync(default))!, default);
        Assert.Equal(0, model.Count);
        db.ChangeTracker.Clear();
        Assert.True(await monitor.ConfigureAsync(request, default));
        await monitor.ReviewAsync((await monitor.ClaimAsync(default))!, default);
        db.ChangeTracker.Clear();
        var view = await monitor.ReadAsync(false, 0, false, default);
        var review = view.Reviews.First();
        Assert.True(review.FrameCheck?.Samples.Count > 0, review.Reason + " " + review.FrameCheck?.Status);
        var frames = review.FrameCheck!.Samples;
        Assert.InRange(frames.Count, 1, 5);
        Assert.Equal(Name, frames[0].Title);
        Assert.All(frames, f => Assert.InRange(f.Seconds, 1, 11));
        Assert.DoesNotContain(path, (await db.MetadataReviews.SingleAsync(r => r.Id == review.Id)).FrameCheckJson!);
        var sent = Assert.IsType<AssistantFrameMessage>(Assert.Single(model.FrameRequest!.Messages));
        Assert.Empty(model.FrameRequest.Tools);
        Assert.DoesNotContain("private", sent.Text);
        Assert.DoesNotContain(Name, sent.Text);
        Assert.Equal(frames.Count, sent.Thumbnails.Count);
        using var image = SKBitmap.Decode(sent.Thumbnails[0]);
        Assert.InRange(image.Width, 1, 640);
        Assert.InRange(image.Height, 1, 480);
        Assert.Equal(ambiguous ? 1 : 2, view.Calls);
        if (ambiguous) {
            Assert.Empty(db.EntityDescriptions);
            Assert.Equal(2, review.Options.Count);
            Assert.Contains("Title card", review.Options[0].Evidence);
            var scene = new AssistantScene(new EfAssistantCatalogReader(db, new(db, admin), admin), sampler, model, admin,
                new(null, string.Empty), process, new());
            var consent = Assert.IsType<AssistantSceneConsent>(await scene.PreviewAsync(id, false, default));
            var calls = model.Count;
            Assert.Null(await scene.InspectAsync(id, new(consent with { Model = "another" }, 6, false), default));
            model.AllowImages = true;
            Assert.Null(await scene.InspectAsync(id, new(consent, 6, false), default));
            model.AllowImages = false;
            Assert.Equal(calls, model.Count);
            var observations = await scene.InspectAsync(id, new(consent, 6, false), default);
            Assert.Equal(new[] { 1, 6, 11 }, observations!.Select(x => x.Seconds));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-10));
            Assert.Null(await scene.InspectAsync(id, new(consent, 6, false), default));
            Assert.Equal(calls + 1, model.Count);
            Assert.Null(await monitor.SelectAsync(review.Id, new(review.Options[1].Id, null), false, default));
        } else {
            Assert.Equal(Synopsis, review.Description);
            Assert.Contains("matching credits", review.Reason);
            var prompt = Assert.IsType<AssistantUserMessage>(Assert.Single(model.Request!.Messages));
            Assert.DoesNotContain("First Actor", prompt.Text);
            Assert.DoesNotContain("private phrase", prompt.Text);
            await monitor.ReviewAsync((await monitor.ClaimAsync(default))!, default);
            Assert.Equal(2, model.Count);
        }
    }

    [Fact]
    public void SceneTimesStayInsideTheClipAndRestoreThePlaybackOffset() {
        Assert.Equal(new[] { 0, 5 }, AssistantScene.ScenePoints(6, 0));
        Assert.Equal(new[] { 4, 10, 16 }, AssistantScene.ScenePoints(20, null));
        var cue = Assert.Single(AssistantScene.Offset("""
            WEBVTT

            00:00:03.200 --> 00:00:09.800
            <i>Look!</i>

            00:00:10.000 --> 00:00:11.000
            Outside sample
            """, 91, 8));
        Assert.Equal("Look!", cue.Text);
        Assert.Equal(94.2, cue.StartSeconds, 3);
        Assert.Equal(99, cue.EndSeconds);
    }

    [Fact]
    public async Task FramesRejectPartialRepliesAndConflictingTextAndNeverPromoteSceneryAlone() {
        var model = new FakeModel();
        var vision = (await model.ResolveAsync(AssistantModelRole.Vision, default))!;
        var facts = new MetadataFacts("Disc 3", [], "Island Stories", null, null, 1, 2, true, null,
            new Dictionary<string, string>(), Lines);
        var signal = MetadataMatch.Evaluate(facts, Match);
        var frame = new MetadataFrame(40, Name, null, 1, 2, [], ["lighthouse"], false);
        foreach (var bad in new[] { frame with { Episode = 3 }, frame with { Uncertain = true },
            frame with { Title = null }, frame with { Title = "Island Stories" } }) {
            Assert.False(FrameIdentification.Compare(facts, [bad], Match).Corroborated(signal, true));
        }
        Assert.False(FrameIdentification.Compare(facts, [frame, frame with { Title = "Another film" }], Match).Corroborated(signal, true));
        Assert.False(FrameIdentification.Compare(facts, [frame], Match).Corroborated(signal with { Terms = 0 }, true));
        Assert.True(FrameIdentification.Compare(facts, [frame], Match).Corroborated(signal, true));
        foreach (var invalid in new[] { "[]", "[null]", """[{"Number":1,"Title":"Lost at sea"}]""", "yes" }) {
            model.Response = invalid;
            Assert.Null(await FrameIdentification.ReadAsync(vision, [new(4, [1])], default));
        }
    }

    private sealed class TempCache : IDisposable {
        private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
        public string Path => folder.FullName;
        public void Dispose() => folder.Delete(true);
    }

    private sealed class Router(bool supportsSeries = true) : IPluginIdentityRouter {
        public Task<IReadOnlyList<PluginIdentityRoute>> ResolveAsync(string kind, IdentifyAction action,
            IReadOnlyList<ExternalIdentity> ids, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PluginIdentityRoute>>(!supportsSeries && kind == EntityKind.VideoSeries.ToCode()
                ? [] : [new("fixture", ids.Single())]);
    }

    private sealed class PosterFixture : HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
            var size = request.RequestUri?.AbsolutePath switch { "/flat" => 900, "/large" => 600, "/padded" => 800, _ => 300 };
            using var bitmap = new SKBitmap(size, size * 3 / 2);
            bitmap.Erase(SKColors.Teal);
            using var canvas = new SKCanvas(bitmap);
            using var paint = new SKPaint { Color = SKColors.White };
            if (size != 900) canvas.DrawCircle(size / 2, size * 3 / 4, size / 3, paint);
            if (size == 800) {
                paint.Color = SKColors.Black;
                canvas.DrawRect(0, 0, size, 140, paint);
                canvas.DrawRect(0, bitmap.Height - 140, size, 140, paint);
            }
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(data.ToArray()) });
        }
    }

    private sealed class FakeModel : IAssistantModelResolver, IAssistantChatModel {
        private readonly Guid provider = Guid.NewGuid();
        public AssistantModelRequest? FrameRequest;
        public int Count;
        public bool AllowImages, CleanAlternative;
        public AssistantModelRequest? Request;
        public string? Response;
        public Task<ResolvedAssistantModel?> ResolveAsync(AssistantModelRole role, CancellationToken token) =>
            Task.FromResult<ResolvedAssistantModel?>(new(new(provider, "Local", AssistantProviderKind.OpenAiCompatible, "local",
                new HashSet<AssistantEgressCategory> { AssistantEgressCategory.Metadata,
                    AllowImages && role == AssistantModelRole.Vision ? AssistantEgressCategory.Artwork : AssistantEgressCategory.Frames }), this));
        public Task<ResolvedAssistantModel?> ResolveAsync(AssistantModelRole role, AssistantModelSelection selection, CancellationToken token) =>
            throw new NotSupportedException();
        public async IAsyncEnumerable<AssistantModelUpdate> StreamAsync(AssistantModelRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token) {
            await Task.Yield();
            Count++;
            Request = request;
            if (request.Messages[0] is AssistantFrameMessage frames) {
                FrameRequest = request;
                yield return new AssistantTextDelta(Response ?? System.Text.Json.JsonSerializer.Serialize(frames.Thumbnails.Select((_, i) =>
                    new { Number = i + 1, Title = i == 0 ? Name : "", Year = 2001, Season = 1, Episode = 2,
                        Credits = new[] { "First Actor" }, Details = new[] { "lighthouse" }, Uncertain = false })));
            } else if (request.Messages[0] is AssistantArtworkMessage) {
                var first = new { Number = 1, Title = Name, Year = 2001, Season = 1, Episode = 2, Edition = "Extended cut",
                    WrongSubject = false, Watermark = false, Cropped = false, Placeholder = false, Uncertain = false };
                yield return new AssistantTextDelta(Response ?? System.Text.Json.JsonSerializer.Serialize(new[] {
                    first, first with { Number = 2, Edition = "", Watermark = !CleanAlternative }
                }));
            } else yield return new AssistantTextDelta(FrameRequest == null ? "2" : "1");
        }
    }

    private sealed class Plugin : IIdentifyProviderService {
        internal Guid? Series;
        internal int Lookups;
        internal bool Ambiguous, MoreArt, Direct;
        internal string Studio = "Harbor Films";
        public Task<IReadOnlyList<PluginProvider>> ListProvidersAsync(string? kind, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PluginProvider>>([new("fixture", "Fixture", "1", true, true, false,
                Series == null ? [new(EntityKind.VideoEpisode.ToCode(), [])] : [new(EntityKind.VideoEpisode.ToCode(), []), new(EntityKind.VideoSeries.ToCode(), [])], [], [])]);
        public Task<IdentifyPluginResponse> IdentifyAsync(Guid id, string provider, IdentifyQuery? query,
            IReadOnlyDictionary<string, string>? parentExternalIds, bool hideNsfw, CancellationToken token,
            bool cascadeChildren = true, IIdentifyCascadeSink? sink = null, bool hydrateRelationships = true) {
            Lookups++;
            if (id == Series) return Task.FromResult(IdentifyPluginResponse.Match(new("fixture", provider, EntityKind.VideoSeries,
                1m, null, new(Name, Synopsis, Ids, [], [], null, [], new Dictionary<string, string>(), new Dictionary<string, int>(),
                    new Dictionary<string, int>(), "PG"), [], [], [], id)));
            if (!Direct && query == null) return Task.FromResult(IdentifyPluginResponse.Candidates(EntityKind.VideoEpisode,
                [new(new Dictionary<string, string> { ["catalog"] = "42" }, Ambiguous ? Name : "An unrelated episode", null, Ambiguous ? Synopsis : "A garden.", null, null), Match]));
            var patch = new EntityMetadataPatch(Name, Synopsis, Ids, [], ["Adventure", "Duplicate", "Unknown"], Studio,
                [new("First Actor", CreditRole.Actor.ToCode(), "Captain", 0), new("Same Name", CreditRole.Actor.ToCode(), null, 1)],
                new Dictionary<string, string> { [EntityDateType.Air.ToCode()] = "2001-02", [EntityDateType.Release.ToCode()] = "invalid" },
                new Dictionary<string, int>(), new Dictionary<string, int> { [EntityPositionCodes.Episode] = 2, [EntityPositionCodes.Season] = 1 }, "PG");
            var images = new List<ImageCandidate> { new(MediaImageKind.Poster.ToCode(), "https://example.invalid/test.jpg", provider, 1, null, null, null) };
            if (MoreArt) images.Add(new(MediaImageKind.Poster.ToCode(), "https://example.invalid/large", provider, 2, null, null, null));
            return Task.FromResult(IdentifyPluginResponse.Match(new("fixture", provider, EntityKind.VideoEpisode, 1m, null, patch,
                images, [], [], id)));
        }
        public Task<bool> ApplyAsync(Guid id, EntityMetadataProposal proposal, IReadOnlyCollection<string> selectedFields,
            IReadOnlyDictionary<string, string?>? selectedImages, CancellationToken token, IIdentifyApplyProgressReporter? progress = null) =>
            throw new NotSupportedException();
    }
}
