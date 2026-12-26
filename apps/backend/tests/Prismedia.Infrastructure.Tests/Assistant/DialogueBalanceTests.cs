using Prismedia.Application.Assistant;
using Prismedia.Application.Settings;
using Prismedia.Infrastructure.Assistant;
using Prismedia.Infrastructure.Settings;

namespace Prismedia.Infrastructure.Tests.Assistant;

public sealed class DialogueBalanceTests {
    [Fact]
    public void RequiresRepeatedEvidenceAndDistinguishesBuriedSpeechFromOverallGain() {
        // Two scenes, each with ten speech blocks, ten other blocks and an ambiguous tail.
        const int block = 5120;
        var probabilities = Enumerable.Repeat(.95f, 100).Concat(Enumerable.Repeat(.03f, 100))
            .Concat(Enumerable.Repeat(.5f, 100)).ToArray();
        static float[] Mix(float voice, float background) => Enumerable.Repeat(voice, 10 * block)
            .Concat(Enumerable.Repeat(background, 10 * block)).Concat(Enumerable.Repeat(.99f, 10 * block)).ToArray();
        var source = Mix(.04f, .08f);
        using var changed = new DialogueBalance();
        var delayed = new float[960].Concat(Mix(.01f, .08f)).ToArray();
        changed.Accumulate(0, source, probabilities, delayed, 60);
        Assert.Null(changed.Describe());
        Assert.Null(changed.Compare().Passed);
        changed.Accumulate(1, source, probabilities, delayed, 60);
        Assert.False(changed.Compare().Passed);
        using var gain = new DialogueBalance();
        using var recovered = new DialogueBalance();
        using var silence = new DialogueBalance();
        for (int i = 0; i < 2; i++) {
            gain.Accumulate(i, source, probabilities, Mix(.02f, .04f), 0);
            recovered.Accumulate(i, Mix(.01f, .08f), probabilities, source, 0);
            silence.Accumulate(i, Mix(0, .08f), probabilities, source, 0);
        }
        Assert.True(gain.Compare().Passed);
        Assert.Contains("Possible quiet dialogue", recovered.Describe());
        Assert.True(recovered.Compare().Passed);
        Assert.Null(silence.Describe());
    }

    [Fact]
    public async Task WorkerUsesLiveSwitchesForEachRankingPrompt() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var storage = new EfSettingsPersistence(db);
        var settings = new SettingsService(new CachedSettingsPersistence(storage, new SettingsSnapshotCache()));
        await settings.GetCatalogAsync(default);
        var enabled = await UpgradeSignals.ReadAsync(settings, default);
        Assert.Contains("dialogue gap", enabled.SystemPrompt());
        await storage.SaveSettingOverrideAsync(AppSettings.UpgradeSignals.DialogueBalance.Key, "false", default);
        var disabled = await UpgradeSignals.ReadAsync(settings, default);
        Assert.False(disabled.DialogueBalance);
        Assert.DoesNotContain("dialogue", disabled.SystemPrompt());
        Assert.Contains("video bitrate", disabled.SystemPrompt());
        var basic = (disabled with { VideoBitrate = false, LanguageTags = false, Runtime = false }).SystemPrompt();
        Assert.DoesNotContain("bitrate", basic);
        Assert.DoesNotContain("language tags", basic);
        Assert.DoesNotContain("runtime", basic);
        Assert.Contains("safety checks", basic);
    }
}
