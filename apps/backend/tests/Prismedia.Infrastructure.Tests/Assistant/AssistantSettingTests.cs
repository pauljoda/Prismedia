using Prismedia.Contracts.Assistant;
using System.Text.Json;
using Prismedia.Application.Assistant;
using Prismedia.Application.Assistant.Tools;
using Prismedia.Application.Settings;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Settings;

namespace Prismedia.Infrastructure.Tests.Assistant;

public sealed class AssistantSettingTests {
    [Fact]
    public async Task SearchAndPreviewUseFreshValuesAndKeepServerPathsPrivate() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var persistence = new EfSettingsPersistence(db);
        var settings = new SettingsService(new CachedSettingsPersistence(persistence, new SettingsSnapshotCache()));
        var scan = AppSettings.Scan.IntervalMinutes;
        var path = AppSettings.Acquisition.RecycleBinPath;
        await settings.GetCatalogAsync(default);
        await persistence.SaveSettingOverrideAsync(scan.Key, "75", default);
        await persistence.SaveSettingOverrideAsync(path.Key, JsonSerializer.Serialize("/private/folder"), default);
        var search = new FindSettingsTool(settings);
        var store = new PreviewStore();
        var propose = new ProposeSettingTool(settings, store, TimeProvider.System);
        var tools = new AssistantToolRegistry([search, propose]);
        var authority = new AssistantRunAuthority(AssistantAutonomyLevel.Investigate, true, true);
        Assert.Empty(tools.OfferedTo(authority with { IsAdmin = false }));
        Assert.Equal(2, tools.OfferedTo(authority).Count);
        var context = new AssistantToolContext(Guid.NewGuid(), Guid.NewGuid(), authority, true, null, new HashSet<AssistantEgressCategory>());
        var result = await search.InvokeAsync(JsonSerializer.SerializeToElement(new { query = "scan interval" }), context, default);
        var matches = JsonSerializer.Deserialize<JsonElement[]>(result.ModelText)!;
        Assert.InRange(matches.Length, 1, 4);
        Assert.Equal(scan.Key, matches[0].GetProperty("key").GetString());
        Assert.Equal(75, matches[0].GetProperty("current").GetInt32());
        Assert.True(result.ModelText.Length < 2400);
        var paths = await search.InvokeAsync(JsonSerializer.SerializeToElement(new { query = path.Label }), context, default);
        Assert.DoesNotContain("/private/folder", paths.ModelText);
        Task<AssistantToolOutcome> Preview(string key, object value) =>
            propose.InvokeAsync(JsonSerializer.SerializeToElement(new { key, value }), context, default);
        Assert.NotNull((await Preview(path.Key, "/new/folder")).Error);
        Assert.NotNull((await Preview(scan.Key, 0)).Error);
        Assert.Null((await Preview(scan.Key, 75)).Error);
        Assert.Empty(context.Proposals);
        Assert.Null((await Preview(scan.Key, 90)).Error);
        var card = Assert.Single(context.Proposals);
        Assert.Equal(scan.Label, card.Summary);
        Assert.Equal("75", card.Values.Setting!.BeforeLabel);
        Assert.Equal("90", card.Values.Setting.AfterLabel);
        Assert.Equal(AssistantProposalStatus.Pending, Assert.Single(store.Cards).Status);
        Assert.Equal("75", (await persistence.LoadSettingOverridesAsync(default))[scan.Key]);

        Assert.Null((await Preview(AppSettings.Subtitles.PreferredLanguages.Key, new[] {
            new { term = "English", weight = 100 }, new { term = "Signs & Songs", weight = -50 }
        })).Error);
        var terms = context.Proposals.Last().Values.Setting!;
        Assert.Equal("English +100, Eng +80", terms.BeforeLabel);
        Assert.Equal("English +100, Signs & Songs -50", terms.AfterLabel);
        Assert.Equal(-50, terms.After[1].GetProperty("weight").GetInt32());

        Assert.Null((await Preview(AppSettings.Identify.DefaultProviders.Key,
            new Dictionary<string, string> { [EntityKind.Movie.ToCode()] = "Example" })).Error);
        var providers = context.Proposals.Last().Values.Setting!;
        Assert.Equal("Automatic", providers.BeforeLabel);
        Assert.Equal($"{EntityKindRegistry.Describe(EntityKind.Movie).DisplayName} → Example", providers.AfterLabel);
    }

    [Fact]
    public async Task OnlyOneConcurrentApprovalWinsAndUndoCannotOverwriteANewerSetting() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var cache = new SettingsSnapshotCache();
        var key = AppSettings.Scan.IntervalMinutes.Key;
        async Task<bool> Change(string? before, string? after) {
            await using var db = database.CreateContext();
            return await new EfConditionalSettingWriter(db, cache, TimeProvider.System).TryReplaceAsync(key, before, after, default);
        }
        await using var reader = database.CreateContext();
        var settings = new SettingsService(new CachedSettingsPersistence(new EfSettingsPersistence(reader), cache));
        Assert.Equal(60, (await settings.GetSettingAsync(key, default)).Value.GetInt32());
        var attempts = await Task.WhenAll(Change(null, "90"), Change(null, "120"));
        Assert.Single(attempts, won => won);
        var winner = attempts[0] ? "90" : "120";
        Assert.Equal(winner, (await settings.GetSettingAsync(key, default)).Value.GetRawText());
        Assert.True(await Change(winner, "150"));
        Assert.False(await Change(winner, null));
        Assert.Equal(150, (await settings.GetSettingAsync(key, default)).Value.GetInt32());
        Assert.True(await Change("150", null));
        Assert.True((await settings.GetSettingAsync(key, default)).IsDefault);
    }

    private sealed class PreviewStore : IAssistantProposalStore {
        public List<AssistantProposal> Cards { get; } = [];
        public Task AddAsync(AssistantProposal proposal, CancellationToken cancellationToken) {
            Cards.Add(proposal);
            return Task.CompletedTask;
        }

        public Task<AssistantProposal?> GetAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> TransitionAsync(Guid id, AssistantProposalStatus from, AssistantProposalStatus to, string? result,
            CancellationToken cancellationToken, AssistantProposalUndo? undo = null,
            IReadOnlyList<AssistantProposalTarget>? targets = null) => throw new NotSupportedException();
    }
}
