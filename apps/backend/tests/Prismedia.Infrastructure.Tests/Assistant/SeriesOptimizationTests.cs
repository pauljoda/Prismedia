using Microsoft.EntityFrameworkCore;
using Npgsql;
using Prismedia.Application.Acquisition;
using Prismedia.Application.Assistant;
using Prismedia.Application.Jobs.Scanning;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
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
        Assert.False(OptimizeEpisodesSkill.Matches(plan, candidate with { Accepted = false }));
        Assert.False(OptimizeEpisodesSkill.Matches(plan with { TargetHeight = 2160 }, candidate));
        Assert.False(OptimizeEpisodesSkill.Matches(plan with { RequireReleaseText = "Original" }, candidate));
        Assert.False(OptimizeEpisodesSkill.Matches(plan, candidate with {
            Release = candidate.Release with { Title = candidate.Release.Title + " UPSCALE" }
        }));
    }

    [Fact]
    public async Task ComparesFiveFramesAndRejectsAnUnrelatedCut() {
        var folder = Directory.CreateTempSubdirectory();
        try {
            var process = new Infrastructure.Processes.ProcessExecutor();
            async Task<string> Sample(string file, string filter) {
                var path = Path.Combine(folder.FullName, file);
                var result = await process.RunAsync("ffmpeg", ["-nostdin", "-v", "error", "-f", "lavfi", "-i", filter,
                    "-t", "4", "-threads", "1", "-c:v", "ffv1", path], null, default);
                Assert.True(result.ExitCode == 0, result.StandardError);
                return path;
            }
            var original = await Sample("source.mkv", "testsrc2=size=320x180:rate=10");
            var scaled = await Sample("scaled.mkv", "testsrc2=size=320x180:rate=10,scale=640:360");
            var other = await Sample("other.mkv", "testsrc2=size=320x180:rate=10,hflip");
            var scenes = new EpisodeSceneCheck(process, new());
            Assert.True(await scenes.MatchesAsync(original, scaled, 4, default));
            Assert.False(await scenes.MatchesAsync(original, other, 4, default));
        } finally {
            folder.Delete(true);
        }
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
            var recovery = new EpisodeRecovery(db, TimeProvider.System, new PostgresLibraryFileMutationGuard(data),
                new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)), new VideoScanConcurrencyGate(),
                new JobQueueService(db), admin, new EfAssistantSeriesReader(db, visibility, admin, new EfWantedSuppressionStore(db)), new(new(), new()));
            var files = new AtomicUpgradeFilePlan(owned, incoming, new(8, File.GetLastWriteTimeUtc(owned)),
                new(8, File.GetLastWriteTimeUtc(incoming)), BookFormatTier.Unknown);
            var checkpoint = new AtomicUpgradeCheckpoint(Guid.NewGuid(), Guid.NewGuid(), parent, episode, source, EntityKind.VideoEpisode,
                files, incoming, null, new(release, null, null));
            var target = new UpgradeReplaceTarget(parent, episode, owned, new(BookSourceTier.Unknown, BookFormatTier.Unknown),
                release, incoming, null, null, EntityKind.VideoEpisode);
            var inspection = new MediaUpgradePayloadInspection(480, 1080, false, false, 1400, 1400, ["eng"]);
            Assert.NotNull(await recovery.PrepareAsync(child, target, checkpoint, inspection with { CandidateDurationSeconds = 1000 }, default));
            Assert.Null(await recovery.PrepareAsync(child, target, checkpoint, inspection, default));
            File.WriteAllText(incoming, "tampered");
            Assert.NotNull(await recovery.ValidateAsync(child, checkpoint, default));
            File.WriteAllText(incoming, "upgraded");
            Assert.Null(await recovery.ValidateAsync(child, checkpoint, default));
            File.Replace(incoming, owned, checkpoint.BackupPath);
            await recovery.InstalledAsync(child, checkpoint, default);
            Assert.True(await recovery.RetainAsync(child, checkpoint, default));
            var installed = Assert.Single(Assert.Single(await store.ListAsync(series, true, default)).Changes);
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
