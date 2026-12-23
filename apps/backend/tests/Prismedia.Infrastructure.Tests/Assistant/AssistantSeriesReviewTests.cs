using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Application.Assistant.Tools;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Assistant;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Requests;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests.Assistant;

public sealed class AssistantSeriesReviewTests {
    [Fact]
    public async Task InvestigationChecksTheWholeVisibleSeriesAndOnlyPreviewsUnambiguousMissingEpisodes() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var admin = TestUserContext.Admin();
        var now = DateTimeOffset.UtcNow;
        void Position(Guid id, string code, int value) => db.EntityPositions.Add(new EntityPositionRow {
            EntityId = id, Code = code, Value = value, UpdatedAt = now
        });
        Guid Add(EntityKind kind, Guid? parent, int? seasonNumber = null, int? number = null, bool hidden = false, string? file = null, string? date = "2020-02-02") {
            var id = Guid.NewGuid();
            db.Entities.Add(new EntityRow {
                Id = id, KindCode = kind.ToCode(), ParentEntityId = parent, Title = hidden ? "Private" : $"Title {number}",
                IsWanted = number.HasValue && file is null, IsNsfw = hidden, CreatedAt = now, UpdatedAt = now
            });
            if (seasonNumber.HasValue) Position(id, EntityPositionCodes.Season, seasonNumber.Value);
            if (number.HasValue) Position(id, EntityPositionCodes.Episode, number.Value);
            if (file is not null) db.EntityFiles.Add(new EntityFileRow { Id = Guid.NewGuid(), EntityId = id, Path = file, CreatedAt = now, UpdatedAt = now });
            if (date is not null && number.HasValue) db.EntityDates.Add(new EntityDateRow {
                EntityId = id, Code = EntityDateType.Air.ToCode(), Value = date, UpdatedAt = now
            });
            return id;
        }
        var series = Add(EntityKind.VideoSeries, null);
        var season = Add(EntityKind.VideoSeason, series, 1);
        var ready = Add(EntityKind.VideoEpisode, season, 1, 1);
        Add(EntityKind.VideoEpisode, series, 1, 1, hidden: true);
        Add(EntityKind.VideoEpisode, season, 1, 2, file: "/private/shared");
        Add(EntityKind.VideoEpisode, season, 1, 3, file: "/private/shared");
        Add(EntityKind.VideoEpisode, series, 1, 4);
        Add(EntityKind.VideoEpisode, season, 1, 4);
        var paused = Add(EntityKind.VideoEpisode, season, 1, 5);
        var importing = Add(EntityKind.VideoEpisode, season, 1, 6);
        var failed = Add(EntityKind.VideoEpisode, season, 1, 7);
        var special = Add(EntityKind.VideoEpisode, series, 0, 1);
        Add(EntityKind.VideoEpisode, series, 1, 8, date: "2999-03-20");
        Add(EntityKind.VideoEpisode, season, null, 9);
        Add(EntityKind.VideoEpisode, season, 1, 10, date: null);
        var removed = Add(EntityKind.VideoEpisode, season, 1, 11);
        db.EntityExternalIds.Add(new EntityExternalIdRow { Id = Guid.NewGuid(), EntityId = removed, Provider = ExternalIdProviders.Tmdb, Value = "11", CreatedAt = now, UpdatedAt = now });
        db.WantedSuppressions.Add(new WantedSuppressionRow { Id = Guid.NewGuid(), Provider = ExternalIdProviders.Tmdb, ItemId = "11", Kind = EntityKind.VideoEpisode, Title = "Removed", CreatedAt = now });
        db.Monitors.Add(new MonitorRow { Id = Guid.NewGuid(), EntityId = paused, Kind = EntityKind.VideoEpisode, Status = MonitorStatus.Paused, CreatedAt = now, UpdatedAt = now });
        db.Acquisitions.Add(new AcquisitionRow { Id = Guid.NewGuid(), EntityId = importing, Kind = EntityKind.VideoEpisode, Status = AcquisitionStatus.Importing, CreatedAt = now, UpdatedAt = now });
        db.AcquisitionHistory.Add(new AcquisitionHistoryRow { Id = Guid.NewGuid(), EntityId = failed, Kind = EntityKind.VideoEpisode, Event = AcquisitionHistoryEvent.DownloadFailed, CreatedAt = now });
        await db.SaveChangesAsync();

        var visibility = new EfEntityLibraryVisibilityFilter(db, admin);
        var reader = new EfAssistantSeriesReader(db, visibility, admin, new EfWantedSuppressionStore(db));
        var review = new AssistantSeriesReview(reader, TimeProvider.System);
        var assessment = new SeriesAssessmentService(reader, review, new EfSeriesOptimizationStore(db, TimeProvider.System, admin, visibility));
        var tool = new InvestigateSeriesTool(new EfAssistantCatalogReader(db, visibility, admin), review, reader, assessment);
        var owner = new AssistantRunAuthority(AssistantAutonomyLevel.Investigate, true, true);
        var context = new AssistantToolContext(Guid.NewGuid(), admin.UserId, owner, true, series, new HashSet<AssistantEgressCategory>());
        var result = await tool.InvokeAsync(JsonSerializer.SerializeToElement(new { upgradeTargetHeight = 1080 }), context, default);
        Assert.Contains("Local 1080p preview", result.ModelText);
        Assert.DoesNotContain("/private", result.ModelText);
        Assert.Null(result.Error);
        Assert.DoesNotContain("/private", result.Output.GetRawText());
        Assert.DoesNotContain("Private", result.ModelText);
        var report = result.Output.Deserialize<AssistantSeriesReport>(AssistantJson.Options)!;
        Assert.Equal(13, report.Total);
        Assert.Contains("Previously removed from Wanted", result.ModelText);
        Assert.Equal(2, report.Attached);
        Assert.Equal(ready, Assert.Single(report.Targets()).EntityId);
        Assert.Contains("Monitor paused", result.ModelText);
        Assert.Contains("Acquisition importing", result.ModelText);
        Assert.Contains("download failed", result.ModelText);
        Assert.Contains("Duplicate episode number", result.ModelText);
        Assert.Contains("Shared source", result.ModelText);
        var specials = await review.CheckAsync(new AssistantSeriesScope(series, 0), true, true, default);
        Assert.Equal(special, Assert.Single(specials!.Targets()).EntityId);

        var store = new PreviewStore();
        var request = new RequestMissingEpisodesTool(store, TimeProvider.System);
        var member = owner with { IsAdmin = false };
        Assert.DoesNotContain(request, new AssistantToolRegistry([tool, request]).OfferedTo(member));
        var publicReport = await review.CheckAsync(report.Scope, true, false, default);
        Assert.Empty(publicReport!.Targets());
        Assert.DoesNotContain("paused", JsonSerializer.Serialize(publicReport));
        var input = JsonSerializer.SerializeToElement(new { reportNumber = 1 });
        Assert.NotNull((await request.InvokeAsync(JsonSerializer.SerializeToElement(new { reportNumber = 2 }), context, default)).Error);
        Assert.Null((await request.InvokeAsync(input, context, default)).Error);
        Assert.NotNull((await request.InvokeAsync(input, context, default)).Error);
        var card = Assert.Single(store.Cards);
        Assert.Equal(AssistantProposalStatus.Pending, card.Status);
        Assert.True(await review.StillEligibleAsync(card.Values.Series!, card.Targets, true, default));
        Assert.Equal(1, await db.Acquisitions.CountAsync());
        db.EntityFiles.Add(new EntityFileRow { Id = Guid.NewGuid(), EntityId = ready, Path = "/private/new", CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync();
        Assert.False(await review.StillEligibleAsync(card.Values.Series!, card.Targets, true, default));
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
