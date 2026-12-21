using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Assistant;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Security;

namespace Prismedia.Infrastructure.Tests.Assistant;

public sealed class AssistantPreferencesTests {
    [Fact]
    public async Task NotesAreExplicitEncryptedIsolatedAndRemovable() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var owner = TestUserContext.Admin();
        var member = TestUserContext.MemberAs(Guid.NewGuid());
        db.Users.Add(new() { Id = owner.UserId, Username = "owner", NormalizedUsername = "OWNER", Enabled = true });
        await db.SaveChangesAsync();
        var protector = new ProviderCredentialProtector(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        var mine = new EfAssistantPreferences(db, owner, protector, TimeProvider.System, new(db, owner));
        var other = new EfAssistantPreferences(db, member, protector, TimeProvider.System, new(db, member));
        Assert.NotNull(await mine.ActivityAsync(false, default));
        Assert.True(await mine.SaveAsync(new(" avoid spoilers ", "original framing", false), default));
        Assert.Null(await mine.ActivityAsync(false, default));
        Assert.Equal("avoid spoilers", (await mine.ReadAsync(default)).ChatNotes);
        Assert.DoesNotContain("spoilers", (await db.Set<AssistantPreferenceRow>().SingleAsync()).Chat);
        Assert.Null((await other.ReadAsync(default)).ChatNotes);
        Assert.False(await other.SaveAsync(new(null, "releases"), default));
        Assert.False(await mine.SaveAsync(new(new string('x', 2001), null), default));
        Assert.True(await mine.SaveAsync(new("", null), default));
        Assert.Null((await db.Set<AssistantPreferenceRow>().AsNoTracking().SingleAsync()).Chat);
        Assert.Null((await mine.ReadAsync(default)).UpgradeNotes);
    }

    [Fact]
    public async Task ConcurrentAdmissionIsAtomicAndPlanUseStaysSeparate() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var owner = TestUserContext.Admin();
        var protector = new ProviderCredentialProtector(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        var settings = new EfAssistantPreferences(db, owner, protector, TimeProvider.System, new(db, owner));
        await using var services = new ServiceCollection().AddScoped(_ => database.CreateContext()).BuildServiceProvider();
        var meter = new AssistantMeter(services, services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System);
        var provider = new AssistantProviderConnection(Guid.NewGuid(), "Plan", AssistantProviderKind.ChatGpt, null, null, true,
            new HashSet<AssistantEgressCategory>(), DateTimeOffset.UtcNow);
        var fake = new FakeModel();
        var wrapped = meter.Wrap(fake, provider, AssistantModelRole.Background, "fixture");
        var request = new AssistantModelRequest("system", [], []) { Work = AssistantWork.ContentFinding };
        Assert.True(await settings.SetLimitsAsync(new(null, null, 1, 0, null), default));
        async Task<bool> Run() {
            try { await wrapped.StreamAsync(request, default).ToListAsync(); return true; }
            catch (AssistantRunException) { return false; }
        }
        Assert.Single(await Task.WhenAll(Run(), Run()), allowed => allowed);
        var report = await settings.UsageAsync(default);
        Assert.Equal(new AssistantConsumption(1, 1, 1, 0, 10, 5, 0, 15, 1), report.Today);
        Assert.Equal(report.Month, Assert.Single(report.Groups).Usage);
        Assert.Equal(AssistantWork.ContentFinding.ToCode(), Assert.Single(report.Automation).Work);
        Assert.True(await settings.SetLimitsAsync(new(null, null, null, null, null, WeeklyPlanAutomationCalls: 1), default));
        Assert.False(await Run());
        Assert.True(await settings.SetLimitsAsync(new(null, null, null, null, null, DailyAutomationTokens: 15), default));
        Assert.False(await Run());
        await meter.Wrap(fake, provider, AssistantModelRole.Chat, "fixture").StreamAsync(request, default).ToListAsync();
        Assert.Equal(2, (await settings.UsageAsync(default)).Today.Calls);
        Assert.NotNull(AssistantUsagePolicy.StopReason(report.Limits, report.Today, report.Month, false, false, true));
        Assert.NotNull(AssistantUsagePolicy.StopReason(new(null, null, null, 10, null), report.Today, report.Month, false, false, false));
        Assert.Null(AssistantUsagePolicy.StopReason(report.Limits, report.Today, report.Month, false, true, false));
    }

    [Fact]
    public async Task WeeklyUsageCrossesMonthButKeepsChatsPrivateAndPlanEstimatesSeparate() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var owner = TestUserContext.UserId;
        var other = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        foreach (var user in new[] { owner, other }) {
            db.Users.Add(new() { Id = user, Username = user.ToString(), NormalizedUsername = user.ToString(), Enabled = true });
        }
        await db.SaveChangesAsync();
        var store = new EfAssistantConversationStore(db, TimeProvider.System);
        foreach (var (user, hidden) in new[] { (owner, false), (owner, true), (other, false) }) {
            var chat = await store.StartTurnAsync(new(user, null, hidden ? "Hidden" : "Visible", null, null, null, !hidden,
                AssistantAutonomyLevel.Investigate, Prismedia.Domain.Assistant.AssistantRunBudget.Investigation), default);
            db.Add(new AssistantCallRow { Id = Guid.NewGuid(), ConversationId = chat!.ConversationId, At = now.AddDays(-1),
                Model = OpenAiReferenceRates.Luna, Plan = true, InputTokens = 100_000, OutputTokens = 10 });
        }
        db.AddRange(
            new AssistantCallRow { Id = Guid.NewGuid(), At = now, Plan = true, Model = OpenAiReferenceRates.Luna, InputTokens = 300_000, OutputTokens = 100 },
            new AssistantCallRow { Id = Guid.NewGuid(), At = now, Plan = true, Model = "unpriced", InputTokens = 15 },
            new AssistantCallRow { Id = Guid.NewGuid(), At = now.AddDays(-4), Plan = true, InputTokens = 900 });
        await db.SaveChangesAsync();
        var report = await AssistantMeter.ReportAsync(db, now, owner, false, AssistantUsagePeriod.Week, default);
        Assert.Equal(2, report.Month.Calls);
        Assert.Equal(5, report.Week.Calls);
        Assert.Equal(0, report.Week.EstimatedUsd);
        Assert.Equal(new AssistantPlanComparison(600145, 600130, 0.09009m), report.Plan);
        Assert.Equal("Visible", Assert.Single(report.Chats).Title);
        Assert.Equal(2, (await AssistantMeter.ReportAsync(db, now, owner, true, AssistantUsagePeriod.Week, default)).Chats.Count);
        Assert.Empty((await AssistantMeter.ReportAsync(db, now, owner, true, AssistantUsagePeriod.Today, default)).Chats);
    }

    private sealed class FakeModel : IAssistantChatModel {
        public async IAsyncEnumerable<AssistantModelUpdate> StreamAsync(AssistantModelRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken) {
            await Task.Yield();
            yield return new AssistantUsageUpdate(10, 5);
        }
    }
}
