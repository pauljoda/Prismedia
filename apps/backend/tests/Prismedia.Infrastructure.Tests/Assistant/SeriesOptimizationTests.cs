using Microsoft.EntityFrameworkCore;
using Npgsql;
using Prismedia.Application.Acquisition;
using Prismedia.Application.Assistant;
using Prismedia.Application.Jobs.Scanning;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Acquisition;
using Prismedia.Infrastructure.Assistant;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Files;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Queue;
using Prismedia.Infrastructure.Requests;

namespace Prismedia.Infrastructure.Tests.Assistant;

public sealed class SeriesOptimizationTests {
    private static readonly SeriesOptimizationRequest Plan = new(true, true, 1080, null, null, null);

    [Fact]
    public void ModelShortlistCannotOverrideAProfileOrTheApprovedFilters() {
        var plan = Plan with { RequireReleaseText = "Dual", ExcludeReleaseText = "Upscale" };
        var candidate = new ScoredRelease(new IndexerRelease("Example S01E02 1080p BluRay Dual", 1024, 1, 1,
            DownloadProtocol.Torrent, null, null, null, null, null, null), null, "Test", true, 1, []);
        Assert.True(OptimizeEpisodesSkill.Matches(plan, candidate));
        var automatic = plan with { Automatic = true, TargetHeight = null };
        var sd = candidate with { Release = candidate.Release with { Title = "Example S01E02 480p DVD Dual" } };
        Assert.True(OptimizeEpisodesSkill.Matches(automatic, sd, 480));
        Assert.False(OptimizeEpisodesSkill.Matches(automatic, sd, 720));
        Assert.True(OptimizeEpisodesSkill.Matches(automatic, candidate, 1080));
        Assert.False(OptimizeEpisodesSkill.Matches(automatic, candidate, 2160));
        Assert.False(OptimizeEpisodesSkill.Matches(automatic, candidate));
        Assert.False(OptimizeEpisodesSkill.Matches(automatic with { Automatic = false }, candidate, 720));
        Assert.False(OptimizeEpisodesSkill.Matches(plan, candidate with { Accepted = false }));
        Assert.False(OptimizeEpisodesSkill.Matches(plan with { TargetHeight = 2160 }, candidate));
        Assert.False(OptimizeEpisodesSkill.Matches(plan with { RequireReleaseText = "Original" }, candidate));
        Assert.False(OptimizeEpisodesSkill.Matches(plan, candidate with {
            Release = candidate.Release with { Title = candidate.Release.Title + " UPSCALE" }
        }));
    }

    [Fact]
    public async Task AutomaticHandoffRechecksTheCurrentMeasuredTier() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var user = TestUserContext.Admin();
        var series = Guid.NewGuid();
        var id = Guid.NewGuid();
        var file = Path.GetTempFileName();
        try {
            await File.WriteAllTextAsync(file, "test");
            db.Users.Add(new UserRow { Id = user.UserId, Username = "admin", NormalizedUsername = "ADMIN", Enabled = true, Role = UserRole.Admin });
            db.Entities.AddRange(new EntityRow { Id = series, KindCode = EntityKind.VideoSeries.ToCode(), Title = "Test series" },
                new EntityRow { Id = id, ParentEntityId = series, KindCode = EntityKind.VideoEpisode.ToCode(), Title = "Test episode" });
            db.EntityPositions.AddRange(new EntityPositionRow { EntityId = id, Code = EntityPositionCodes.Season, Value = 1 },
                new EntityPositionRow { EntityId = id, Code = EntityPositionCodes.Episode, Value = 2 });
            var source = new EntityFileRow { Id = Guid.NewGuid(), EntityId = id, Path = file, SizeBytes = 4 };
            db.EntityFiles.Add(source);
            await db.SaveChangesAsync();
            var plans = new EfSeriesOptimizationStore(db, TimeProvider.System, user, new(db, user));
            Assert.True(await plans.ConfigureAsync(series, Plan with { TargetHeight = null, Automatic = true }, default));
            var claim = Assert.IsType<SeriesReviewClaim>(await plans.ClaimAsync(default));
            var queue = new EfManualAcquisitionStore(db, AcquisitionTestFactory.Store(db), new EfImportTargetIndex(db));
            var episode = new EpisodeOptimizationFinding(id, "Test episode", 1, 2, false, false, true, null, []);
            Task<Guid?> Queue(string title) => queue.PrepareAsync(claim, episode, new(Guid.NewGuid(),
                new ScoredRelease(new IndexerRelease(title, 1024, 1, 1, DownloadProtocol.Torrent, null, null, null, null,
                    null, null), null, "Test", true, 1, [])), default);
            Assert.Null(await Queue("Test series S01E02 1080p"));
            db.MediaSources.Add(new MediaSourceRow { Id = Guid.NewGuid(), EntityId = id, EntityFileId = source.Id,
                SizeBytes = 4, Path = file, Width = 1920, Height = 1080 });
            await db.SaveChangesAsync();
            Assert.Null(await Queue("Test series S01E02 720p"));
            var trial = await queue.PrepareAsync(claim, episode, new(Guid.NewGuid(),
                new ScoredRelease(new IndexerRelease("Test series S01E02 1080p", 1024, 1, 1, DownloadProtocol.Torrent,
                    null, null, null, null, null, null), null, "Test", true, 1, [])), default, requireDialogueImprovement: true);
            Assert.NotNull(trial);
            db.ChangeTracker.Clear();
            var facts = await AcquisitionTestFactory.Store(db).GetUpgradeOwnedQualityAsync(trial.Value, default);
            Assert.True(facts?.RequireDialogueImprovement);
            Assert.Equal(1080, facts?.VideoResolutionTier);
        } finally {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task ComparesRealDetailAgainstUpscalingAndHoldsMismatchedAudioAndCuts() {
        var folder = Directory.CreateTempSubdirectory();
        try {
            var process = new Infrastructure.Processes.ProcessExecutor();
            async Task<string> Sample(string file, string filter, string delay = "anull") {
                var path = Path.Combine(folder.FullName, file);
                var result = await process.RunAsync("ffmpeg", ["-nostdin", "-v", "error", "-f", "lavfi", "-i",
                    "testsrc2=size=640x360:rate=12," + filter, "-f", "lavfi", "-i",
                    "aevalsrc=sin(440*2*PI*t)*(0.4+0.3*sin(7*t*t)):s=44100," + delay,
                    "-t", "9", "-threads", "1", "-c:v", "ffv1", "-c:a", "pcm_s16le", "-metadata:s:a:0", "language=eng", path], null, default);
                Assert.True(result.ExitCode == 0, result.StandardError);
                return path;
            }
            var original = await Sample("source.mkv", "scale=320:180");
            var native = await Sample("native.mkv", "null");
            var scaled = await Sample("scaled.mkv", "scale=320:180,scale=640:360");
            var other = await Sample("other.mkv", "hflip");
            var delayed = await Sample("delay.mkv", "null", "adelay=300");
            var cropped = await Sample("cropped.mkv", "setdar=4/3");
            var scenes = new EpisodeSceneCheck(process, new());
            var captions = Path.Combine(folder.FullName, "captions.srt");
            var captioned = Path.Combine(folder.FullName, "captioned.mkv");
            await File.WriteAllTextAsync(captions, """
                1
                00:00:01,000 --> 00:00:02,000
                First line

                2
                00:00:03,000 --> 00:00:04,000
                Second line

                3
                00:00:06,000 --> 00:00:07,000
                Third line
                """);
            var mux = await process.RunAsync("ffmpeg", ["-nostdin", "-v", "error", "-i", original, "-i", captions,
                "-map", "0", "-map", "1", "-c", "copy", captioned], null, default);
            Assert.True(mux.ExitCode == 0, mux.StandardError);
            Assert.False((await scenes.ReviewAsync(original, captioned, 9, default)).Passed);
            var accessible = await scenes.ReviewAsync(original, captioned, 9, default, checkAddedSubtitles: true);
            Assert.True(accessible.Passed, accessible.Summary);
            Assert.False((await scenes.ReviewAsync(original, captioned, 9, default,
                checkAddedSubtitles: true, requireDialogueImprovement: true)).Passed);
            Assert.Contains(accessible.Checks, check => check.Label == "Subtitles" && check.Passed == true);
            var result = await scenes.ReviewAsync(original, native, 9, default);
            Assert.True(result.Passed, result.Summary);
            var samples = Assert.IsType<Contracts.Assistant.EpisodeEvidence>(await scenes.SamplesAsync(original, native, result, default));
            Assert.Equal(5, samples.Frames.Count);
            Assert.Equal(3, samples.Audio.Count);
            var now = DateTimeOffset.UtcNow;
            var row = new EpisodeUpgradeRow { CreatedAt = now };
            var receipt = new EpisodeRecovery.Receipt(Guid.NewGuid(), Guid.NewGuid(), original, "", "", null, 0, 0, 9, result, native);
            Assert.True(EpisodeRecovery.CanCompare(row, receipt, now));
            Assert.False(EpisodeRecovery.CanCompare(row, receipt, now.AddDays(30)));
            Assert.False(EpisodeRecovery.CanCompare(row, receipt with { Incoming = null }, now));
            Assert.All(samples.Frames, pair => {
                Assert.NotEqual(pair.Original, pair.Candidate);
                Assert.Equal(0xff, Convert.FromBase64String(pair.Original)[0]);
            });
            Assert.All(samples.Audio, pair => Assert.True(Convert.FromBase64String(pair.Candidate).AsSpan().StartsWith("RIFF"u8)));
            Assert.Contains("Detail", (await scenes.ReviewAsync(original, scaled, 9, default)).Summary);
            Assert.Contains("Scene", (await scenes.ReviewAsync(original, other, 9, default)).Summary);
            Assert.Contains("Display", (await scenes.ReviewAsync(original, cropped, 9, default)).Summary);
            Assert.Contains("Soundtrack", (await scenes.ReviewAsync(original, delayed, 9, default)).Summary);
        } finally {
            folder.Delete(true);
        }
    }

    [Fact]
    public void SpeechRequiresStrongLocalEvidence() {
        Assert.Null(EpisodeAudio.ParseDetection("auto-detected language: en (p = 0.48)"));
        Assert.Equal("hindi", EpisodeAudio.ParseDetection("auto-detected language: hi (p = 0.9321)"));
    }

    [Fact]
    public async Task OneWorkerOwnsTheSeriesAndPauseInvalidatesItsApproval() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var admin = TestUserContext.Admin();
        var id = Guid.NewGuid();
        db.Users.Add(new UserRow { Id = admin.UserId, Username = "admin", NormalizedUsername = "ADMIN", Enabled = true, Role = UserRole.Admin });
        db.Entities.Add(new EntityRow { Id = id, KindCode = EntityKind.VideoSeries.ToCode(), Title = "Test series" });
        await db.SaveChangesAsync();
        var store = new EfSeriesOptimizationStore(db, TimeProvider.System, admin, new(db, admin));
        Assert.True(await store.ConfigureAsync(id, Plan, default));
        db.ChangeTracker.Clear();
        var claim = Assert.IsType<SeriesReviewClaim>(await store.ClaimAsync(default));
        Assert.True(await store.CurrentAsync(claim, default));
        var access = new EfAssistantAvailability(db, admin);
        Assert.Equal(new AssistantAvailability(true, false), await access.ReadAsync(default));
        var providerId = Guid.NewGuid();
        db.AssistantProviders.Add(new() { Id = providerId, Name = "Local", Enabled = true, Kind = AssistantProviderKind.OpenAiCompatible,
            EgressJson = System.Text.Json.JsonSerializer.Serialize(new[] { AssistantEgressCategory.Metadata.ToCode() }) });
        db.AssistantModelAssignments.Add(new() { Role = AssistantModelRole.Chat, ProviderId = providerId, Model = "chat" });
        await db.SaveChangesAsync();
        Assert.Equal(new AssistantAvailability(true, false, true), await access.ReadAsync(default));
        db.AssistantModelAssignments.Add(new() { Role = AssistantModelRole.Background, ProviderId = providerId, Model = "local" });
        await db.SaveChangesAsync();
        Assert.True((await access.ReadAsync(default)).UpgradeReady);
        var disabled = new AppSettingRow { Key = Application.Settings.AppSettings.Assistant.Enabled.Key, ValueJson = "false" };
        db.AppSettings.Add(disabled);
        await db.SaveChangesAsync();
        Assert.Equal(new AssistantAvailability(false, false), await access.ReadAsync(default));
        Assert.False(await store.CurrentAsync(claim, default));
        Assert.False(await store.ConfigureAsync(id, Plan, default));
        db.AppSettings.Remove(disabled);
        await db.SaveChangesAsync();
        Assert.Null(await store.ClaimAsync(default));
        Assert.True(Assert.Single(await store.ListAsync(null, true, default)).Running);
        await store.FinishAsync(claim, new("Done", Completed: [Guid.NewGuid()]), default);
        Assert.True(Assert.Single(await store.ListAsync(id, true, default)).CaughtUp);
        await db.SeriesOptimizations.ExecuteUpdateAsync(set => set.SetProperty(row => row.NextCheck, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Null(await store.ClaimAsync(default));
        var season = Guid.NewGuid();
        db.Entities.AddRange(new EntityRow { Id = season, ParentEntityId = id, KindCode = EntityKind.VideoSeason.ToCode() },
            new EntityRow { Id = Guid.NewGuid(), ParentEntityId = season, KindCode = EntityKind.VideoEpisode.ToCode() });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var second = Assert.IsType<SeriesReviewClaim>(await store.ClaimAsync(default));
        Assert.True(await store.ConfigureAsync(id, Plan with { Enabled = false }, default));
        Assert.False(await store.CurrentAsync(second, default));
        await store.FinishAsync(second, new("Stale"), default);
        var view = Assert.Single(await store.ListAsync(id, true, default));
        Assert.False(view.Preferences!.Enabled);
        Assert.DoesNotContain(view.History, item => item.Description == "Stale");
    }

    [Fact]
    public async Task AutomaticPassRemembersReviewedEpisodesUntilThePromptChanges() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var admin = TestUserContext.Admin();
        var id = Guid.NewGuid();
        db.Users.Add(new UserRow { Id = admin.UserId, Username = "admin", NormalizedUsername = "ADMIN", Enabled = true, Role = UserRole.Admin });
        db.Entities.Add(new EntityRow { Id = id, KindCode = EntityKind.VideoSeries.ToCode(), Title = "Test series" });
        await db.SaveChangesAsync();
        var store = new EfSeriesOptimizationStore(db, TimeProvider.System, admin, new(db, admin));
        var plan = Plan with { Automatic = true, TargetHeight = null };
        Assert.True(await store.ConfigureAsync(id, plan, default));
        var episode = Guid.NewGuid();
        db.ChangeTracker.Clear();
        var first = Assert.IsType<SeriesReviewClaim>(await store.ClaimAsync(default));
        Assert.False(await store.CheckNowAsync(id, true, default));
        await store.FinishAsync(first, new("Keep", Cursor: episode, Reviewed: episode), default);
        Assert.True(await store.CheckNowAsync(id, true, default));
        db.ChangeTracker.Clear();
        var next = Assert.IsType<SeriesReviewClaim>(await store.ClaimAsync(default));
        Assert.Contains(episode, next.KnownEpisodes);
        Assert.False(next.Resting);
        Assert.Equal(first.Revision, next.Revision);
        await store.FinishAsync(next, new("Done", Completed: [episode]), default);
        Assert.True(await store.CheckNowAsync(id, true, default));
        db.ChangeTracker.Clear();
        var fresh = Assert.IsType<SeriesReviewClaim>(await store.ClaimAsync(default));
        Assert.False(fresh.Resting);
        Assert.Empty(fresh.KnownEpisodes);
        Assert.Equal(first.Revision, fresh.Revision);
        Assert.True(await store.ConfigureAsync(id, plan with { Tips = "Prefer subtitles" }, default));
        db.ChangeTracker.Clear();
        var edited = Assert.IsType<SeriesReviewClaim>(await store.ClaimAsync(default));
        Assert.Empty(edited.KnownEpisodes);
        Assert.Null(edited.Cursor);
    }

    [Fact]
    public async Task PreviewUsesBoundVideoTracksAndRechecksOutliersWithoutEnrollingTheSeries() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var admin = TestUserContext.Admin();
        var id = Guid.NewGuid();
        db.Entities.Add(new EntityRow { Id = id, KindCode = EntityKind.VideoSeries.ToCode(), Title = "Example" });
        for (var index = 1; index <= 4; index++) {
            var episode = Guid.NewGuid();
            var file = Guid.NewGuid();
            var source = Guid.NewGuid();
            db.Entities.Add(new EntityRow { Id = episode, KindCode = EntityKind.VideoEpisode.ToCode(), ParentEntityId = id });
            db.EntityPositions.Add(new() { EntityId = episode, Code = EntityPositionCodes.Season, Value = 1 });
            db.EntityPositions.Add(new() { EntityId = episode, Code = EntityPositionCodes.Episode, Value = index });
            db.EntityFiles.Add(new() { Id = file, EntityId = episode, Role = EntityFileRole.Source, Path = $"/private/{index}" });
            db.MediaSources.Add(new() { Id = source, EntityId = episode, EntityFileId = file, Path = $"/private/{index}",
                Width = 1920, Height = 1080, DurationSeconds = 1250, VideoCodec = "test", FrameRate = 24 });
            db.MediaStreams.Add(new() { Id = Guid.NewGuid(), EntityId = episode, MediaSourceId = source, StreamIndex = 0,
                Type = StreamKind.Video.ToCode(), BitRate = index == 1 ? 800000 : 5000000 });
            db.MediaStreams.Add(new() { Id = Guid.NewGuid(), EntityId = episode, MediaSourceId = source, StreamIndex = 1,
                Type = StreamKind.Audio.ToCode(), Language = "eng", Channels = 2 });
        }
        await db.SaveChangesAsync();
        var visibility = new EfEntityLibraryVisibilityFilter(db, admin);
        var reader = new EfAssistantSeriesReader(db, visibility, admin, new EfWantedSuppressionStore(db));
        var store = new EfSeriesOptimizationStore(db, TimeProvider.System, admin, visibility);
        var assessment = new SeriesAssessmentService(reader, new(reader, TimeProvider.System), store);
        var allowed = Plan with { IncludeLowBitrate = true };
        var preview = await assessment.ReadAsync(id, true, allowed, default);
        var weak = Assert.Single(preview!.Episodes, item => item.Episode.CanSearch);
        Assert.Contains("english", weak.Measurements);
        Assert.DoesNotContain("/private", System.Text.Json.JsonSerializer.Serialize(preview));
        Assert.False(await db.SeriesOptimizations.AnyAsync());
        Assert.False(await db.Acquisitions.AnyAsync());
        var selected = weak.Episode.EpisodeId;
        Assert.False(await assessment.StillLowBitrateAsync(id, selected, true, Plan, default));
        Assert.True(await assessment.StillLowBitrateAsync(id, selected, true, allowed, default));
        await db.MediaStreams.Where(row => row.EntityId == selected).ExecuteUpdateAsync(set => set.SetProperty(row => row.BitRate, 5000000));
        Assert.False(await assessment.StillLowBitrateAsync(id, selected, true, allowed, default));
    }

    [Fact]
    public async Task RecoveryBindsBothFilesAndRefusesDriftThenRestoresJustTheOriginal() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        await using var data = NpgsqlDataSource.Create(db.Database.GetConnectionString()!);
        var admin = TestUserContext.Admin();
        var series = Guid.NewGuid();
        var episode = Guid.NewGuid();
        var source = Guid.NewGuid();
        var parent = Guid.NewGuid();
        var child = Guid.NewGuid();
        var folder = Directory.CreateTempSubdirectory();
        try {
            var owned = Path.Combine(folder.FullName, "episode.mkv");
            var incoming = Path.Combine(folder.FullName, "incoming.mkv");
            File.WriteAllText(owned, "original");
            File.WriteAllText(incoming, "upgraded");
            db.Users.Add(new UserRow { Id = admin.UserId, Username = "admin", NormalizedUsername = "ADMIN", Enabled = true, Role = UserRole.Admin });
            db.Entities.AddRange(new EntityRow { Id = series, KindCode = EntityKind.VideoSeries.ToCode(), Title = "Series" },
                new EntityRow { Id = episode, KindCode = EntityKind.VideoEpisode.ToCode(), Title = "Episode", ParentEntityId = series });
            db.EntityFiles.Add(new EntityFileRow { Id = source, EntityId = episode, Role = EntityFileRole.Source, Path = owned });
            db.Acquisitions.Add(new AcquisitionRow { Id = parent, EntityId = episode, Kind = EntityKind.VideoEpisode,
                FinalSourcePath = owned, Status = AcquisitionStatus.Imported });
            await db.SaveChangesAsync();
            var visibility = new EfEntityLibraryVisibilityFilter(db, admin);
            var store = new EfSeriesOptimizationStore(db, TimeProvider.System, admin, visibility);
            await store.ConfigureAsync(series, Plan, default);
            var claim = (await store.ClaimAsync(default))!;
            const string release = "Show S01E01 1080p";
            db.EpisodeUpgrades.Add(new EpisodeUpgradeRow { SeriesId = series, EpisodeId = episode, Revision = claim.Revision,
                ParentId = parent, ChildId = child, Release = release, Title = "Episode", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            var reader = new EfAssistantSeriesReader(db, visibility, admin, new EfWantedSuppressionStore(db));
            var recovery = new EpisodeRecovery(db, TimeProvider.System, new PostgresLibraryFileMutationGuard(data),
                new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)), new VideoScanConcurrencyGate(),
                new JobQueueService(db), admin, reader, new(new(), new()), new(reader, new(reader, TimeProvider.System), store));
            var files = new AtomicUpgradeFilePlan(owned, incoming, new(8, File.GetLastWriteTimeUtc(owned)),
                new(8, File.GetLastWriteTimeUtc(incoming)), BookFormatTier.Unknown);
            var checkpoint = new AtomicUpgradeCheckpoint(Guid.NewGuid(), Guid.NewGuid(), parent, episode, source, EntityKind.VideoEpisode,
                files, incoming, null, new(release, null, null));
            var target = new UpgradeReplaceTarget(parent, episode, owned, new(BookSourceTier.Unknown, BookFormatTier.Unknown),
                release, incoming, null, null, EntityKind.VideoEpisode);
            var inspection = new MediaUpgradePayloadInspection(480, 1080, false, false, 1400, 1400, ["eng"]);
            Assert.NotNull(await recovery.PrepareAsync(child, target, checkpoint, inspection with { CandidateDurationSeconds = 1000 }, default));
            Assert.NotNull(await recovery.PrepareAsync(child, target, checkpoint, inspection with { OwnedResolutionTier = 1080 }, default));
            Assert.Null(await recovery.PrepareAsync(child, target, checkpoint, inspection, default));
            Assert.NotNull(await recovery.ValidateAsync(child, checkpoint, default));
            Assert.NotNull(await recovery.ReviewMediaAsync(child, checkpoint, default));
            var held = Assert.Single(Assert.Single(await store.ListAsync(series, true, default)).Changes);
            Assert.False(held.Review!.Passed);
            db.Acquisitions.Add(new AcquisitionRow { Id = child, EntityId = episode, Kind = EntityKind.VideoEpisode,
                UpgradeOfAcquisitionId = parent, Status = AcquisitionStatus.ManualImportRequired });
            await db.SaveChangesAsync();
            var state = (await store.InspectAsync(series, [episode], default))[episode];
            Assert.True(state.Held);
            Assert.False(state.Busy);
            await db.Acquisitions.Where(item => item.Id == child).ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, AcquisitionStatus.Imported));
            var pending = await db.EpisodeUpgrades.SingleAsync();
            pending.ReceiptJson = System.Text.Json.JsonSerializer.Serialize(EpisodeRecovery.Read(pending) with {
                Review = new(true, "Confirmed", [])
            });
            await db.SaveChangesAsync();
            pending.RequireDialogueImprovement = true;
            await db.SaveChangesAsync();
            Assert.NotNull(await recovery.ValidateAsync(child, checkpoint, default));
            pending.RequireDialogueImprovement = false;
            await db.SaveChangesAsync();
            File.WriteAllText(incoming, "tampered");
            Assert.NotNull(await recovery.ValidateAsync(child, checkpoint, default));
            File.WriteAllText(incoming, "upgraded");
            Assert.Null(await recovery.ValidateAsync(child, checkpoint, default));
            File.Replace(incoming, owned, checkpoint.BackupPath);
            await recovery.InstalledAsync(child, checkpoint, default);
            Assert.True(await recovery.RetainAsync(child, checkpoint, default));
            var installed = Assert.Single(Assert.Single(await store.ListAsync(series, true, default)).Changes);
            Assert.True(installed.Review!.Passed);
            Assert.Equal(installed.InstalledAt!.Value.AddDays(30), installed.RestoreUntil);
            File.WriteAllText(owned, "modified");
            Assert.False(await recovery.RestoreAsync(series, child, true, default));
            Assert.Equal("modified", File.ReadAllText(owned));
            File.WriteAllText(owned, "upgraded");
            Assert.True(await recovery.RestoreAsync(series, child, true, default));
            Assert.Equal("original", File.ReadAllText(owned));
            Assert.False(await recovery.RestoreAsync(series, child, true, default));
            Assert.True((await store.InspectAsync(series, [episode], default))[episode].Restored);
            await recovery.ExpireAsync(default);
            Assert.True(File.Exists(checkpoint.BackupPath));
            var record = await db.EpisodeUpgrades.SingleAsync();
            record.InstalledAt = DateTimeOffset.UtcNow.AddDays(-31);
            await db.SaveChangesAsync();
            await recovery.ExpireAsync(default);
            Assert.False(File.Exists(checkpoint.BackupPath));
            Assert.Equal("original", File.ReadAllText(owned));
        } finally {
            folder.Delete(true);
        }
    }
}
