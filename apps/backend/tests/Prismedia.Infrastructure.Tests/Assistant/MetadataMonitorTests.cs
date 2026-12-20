using Microsoft.EntityFrameworkCore;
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
    public async Task FollowsIdentifyEvenWhenOffAndOnlyUndoesItsOwnUnchangedValues() {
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
        db.Entities.Add(new() { Id = id, Title = Name, KindCode = EntityKind.VideoEpisode.ToCode(), CreatedAt = now, UpdatedAt = now });
        db.EntityFiles.Add(new() { Id = Guid.NewGuid(), EntityId = id, Role = EntityFileRole.Source, Path = "/sample.mkv" });
        db.EntityPositions.Add(new() { EntityId = id, Code = EntityPositionCodes.Season, Value = 1 });
        db.EntityPositions.Add(new() { EntityId = id, Code = EntityPositionCodes.Episode, Value = 2 });
        db.EntityMetadataFields.Add(new() { EntityId = id, Field = MetadataPatchField.Classification, IsLocked = true, IsCleared = true });
        var subtitleId = Guid.NewGuid();
        db.EntitySubtitles.Add(new() { Id = subtitleId, EntityId = id, Language = "en", Format = "vtt", SourceKey = subtitleId.ToString(),
            StoragePath = "/sample.vtt", SourceFormat = "srt", CreatedAt = now });
        db.SubtitleCueIndexes.Add(new() { EntityId = id, SubtitleId = subtitleId, CueCount = Lines.Length, IndexedAt = now });
        foreach (var line in Lines) db.SubtitleCues.Add(new() { EntityId = id, SubtitleId = subtitleId, StartSeconds = line.Seconds,
            EndSeconds = line.Seconds + 3, Text = line.Text, Language = "en", Ordinal = (int)line.Seconds });
        var job = new JobRunRow { Id = Guid.NewGuid(), Type = JobType.AutoIdentify, Status = JobRunStatus.Running };
        db.JobRuns.Add(job);
        await db.SaveChangesAsync();
        var model = new FakeModel();
        var monitor = new EfMetadataMonitor(db, TimeProvider.System, admin, new(db, admin),
            new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)), new EfAssistantAvailability(db, admin),
            model, new EfIdentifyTargetEligibilityService(db), new Plugin(), new(new EfSettingsPersistence(db)));
        Assert.True(await monitor.ConfigureAsync(new(true), default));
        Assert.Null(await monitor.ClaimAsync(default));
        job.Status = JobRunStatus.Completed;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var lease = Assert.IsType<MetadataLease>(await monitor.ClaimAsync(default));
        Assert.Null(await monitor.ClaimAsync(default));
        await monitor.ReviewAsync(lease, default);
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
        await db.EntityDescriptions.ExecuteUpdateAsync(set => set.SetProperty(d => d.Value, "User edit"));
        Assert.False(await monitor.UndoAsync(review.Id, false, default));
        db.ChangeTracker.Clear();
        await db.EntityDescriptions.ExecuteUpdateAsync(set => set.SetProperty(d => d.Value, Synopsis));
        Assert.True(await monitor.UndoAsync(review.Id, false, default));
        Assert.Empty(await db.EntityDescriptions.ToArrayAsync());
        Assert.False(await monitor.UndoAsync(review.Id, false, default));
        await monitor.ReviewAsync((await monitor.ClaimAsync(default))!, default);
        Assert.Equal(1, model.Count);
        Assert.True(await monitor.ConfigureAsync(new(false), default));
        Assert.Null(await monitor.ClaimAsync(default));
    }

    private sealed class FakeModel : IAssistantModelResolver, IAssistantChatModel {
        public int Count;
        public Task<ResolvedAssistantModel?> ResolveAsync(AssistantModelRole role, CancellationToken token) =>
            Task.FromResult<ResolvedAssistantModel?>(new(new(Guid.NewGuid(), "Local", AssistantProviderKind.OpenAiCompatible, "local",
                new HashSet<AssistantEgressCategory> { AssistantEgressCategory.Metadata }), this));
        public Task<ResolvedAssistantModel?> ResolveAsync(AssistantModelRole role, AssistantModelSelection selection, CancellationToken token) =>
            throw new NotSupportedException();
        public async IAsyncEnumerable<AssistantModelUpdate> StreamAsync(AssistantModelRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token) {
            await Task.Yield();
            Count++;
            yield return new AssistantTextDelta("2");
        }
    }

    private sealed class Plugin : IIdentifyProviderService {
        public Task<IReadOnlyList<PluginProvider>> ListProvidersAsync(string? kind, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PluginProvider>>([new("fixture", "Fixture", "1", true, true, false,
                [new(EntityKind.VideoEpisode.ToCode(), [])], [], [])]);
        public Task<IdentifyPluginResponse> IdentifyAsync(Guid id, string provider, IdentifyQuery? query,
            IReadOnlyDictionary<string, string>? parentExternalIds, bool hideNsfw, CancellationToken token,
            bool cascadeChildren = true, IIdentifyCascadeSink? sink = null, bool hydrateRelationships = true) {
            if (query == null) return Task.FromResult(IdentifyPluginResponse.Candidates(EntityKind.VideoEpisode,
                [new(new Dictionary<string, string> { ["catalog"] = "42" }, "An unrelated episode", null, "A garden.", null, null), Match]));
            var patch = new EntityMetadataPatch(Name, Synopsis, Ids, [], [], null, [], new Dictionary<string, string>(),
                new Dictionary<string, int>(), new Dictionary<string, int> { [EntityPositionCodes.Episode] = 2 }, "PG");
            return Task.FromResult(IdentifyPluginResponse.Match(new("fixture", provider, EntityKind.VideoEpisode, 1m, null, patch, [], [], [], id)));
        }
        public Task<bool> ApplyAsync(Guid id, EntityMetadataProposal proposal, IReadOnlyCollection<string> selectedFields,
            IReadOnlyDictionary<string, string?>? selectedImages, CancellationToken token, IIdentifyApplyProgressReporter? progress = null) =>
            throw new NotSupportedException();
    }
}
