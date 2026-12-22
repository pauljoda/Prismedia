using Prismedia.Application.Requests;
using System.Text.Json;
using Prismedia.Application.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Prismedia.Application.Assistant;
using Prismedia.Application.Collections;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Collections;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Requests;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Tests.Assistant;

/// <summary>
/// Pins who may decide an assistant proposal and that a decision is applied at most once and
/// recorded on the run that proposed it.
/// </summary>
public sealed class AssistantProposalServiceTests {
    private static readonly Guid Owner = Guid.Parse("44444444-4444-4444-4444-444444444444");

    [Fact]
    public async Task DecliningChangesNothingAndRecordsTheDecision() {
        var harness = new Harness();
        var proposal = harness.Add(AssistantActionKind.AddToCollection, new AssistantProposalValues(CollectionTitle: "Rainy day"));

        var (outcome, view) = await harness.Service.DecideAsync(proposal.Id, approve: false, CancellationToken.None);

        Assert.Equal(AssistantDecisionOutcome.Decided, outcome);
        Assert.Equal(AssistantProposalStatus.Declined.ToCode(), view!.Status);
        Assert.Empty(harness.Collections.Created);
        var decision = Assert.Single(harness.Runs.Events);
        Assert.Equal(AssistantEventKind.Decision, decision.Kind);
    }

    [Fact]
    public async Task ApprovingCreatesTheCollectionOnceAndAddsTheTitles() {
        var harness = new Harness();
        var proposal = harness.Add(AssistantActionKind.AddToCollection, new AssistantProposalValues(CollectionTitle: "Rainy day"));

        var (outcome, view) = await harness.Service.DecideAsync(proposal.Id, approve: true, CancellationToken.None);
        var (again, _) = await harness.Service.DecideAsync(proposal.Id, approve: true, CancellationToken.None);

        Assert.Equal(AssistantDecisionOutcome.Decided, outcome);
        Assert.Equal(AssistantProposalStatus.Applied.ToCode(), view!.Status);
        Assert.Equal("Rainy day", Assert.Single(harness.Collections.Created));
        Assert.Equal(proposal.Targets.Select(target => target.EntityId), harness.Collections.Added);
        Assert.Equal(AssistantDecisionOutcome.AlreadyDecided, again);
    }

    [Fact]
    public async Task OnlyThePersonTheRunActedForCanDecide() {
        var harness = new Harness(userId: Guid.NewGuid());
        var proposal = harness.Add(AssistantActionKind.AddToCollection, new AssistantProposalValues(CollectionTitle: "Mine"));

        var (outcome, _) = await harness.Service.DecideAsync(proposal.Id, approve: true, CancellationToken.None);

        Assert.Equal(AssistantDecisionOutcome.NotFound, outcome);
        Assert.Equal(AssistantProposalStatus.Pending, harness.Proposals.Items[proposal.Id].Status);
    }

    [Fact]
    public async Task RequestsAreRefusedOnceThePermissionIsGone() {
        var harness = new Harness(canRequest: false);
        var proposal = harness.Add(AssistantActionKind.Request, new AssistantProposalValues());

        var (outcome, _) = await harness.Service.DecideAsync(proposal.Id, approve: true, CancellationToken.None);

        Assert.Equal(AssistantDecisionOutcome.Forbidden, outcome);
        Assert.Equal(AssistantProposalStatus.Pending, harness.Proposals.Items[proposal.Id].Status);
    }

    [Fact]
    public async Task EpisodeBatchChecksCurrentAdminAndRejectsStaleTargetsBeforeRequests() {
        var scope = new AssistantSeriesScope(Guid.NewGuid(), 2);
        var admin = new Harness(isAdmin: true);
        var card = admin.Add(AssistantActionKind.Request, new AssistantProposalValues(Series: scope));
        var member = new Harness();
        member.Proposals.Items[card.Id] = card;
        Assert.Equal(AssistantDecisionOutcome.AdminRequired, (await member.Service.DecideAsync(card.Id, true, default)).Outcome);
        var result = (await admin.Service.DecideAsync(card.Id, true, default)).Proposal!;
        Assert.Equal(AssistantProposalStatus.Failed.ToCode(), result.Status);
        Assert.Contains("No requests were started", result.Result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EpisodeBatchRecordsOnlyConfirmedRequestsAndNeverReplays(bool interrupt) {
        var scope = new AssistantSeriesScope(Guid.NewGuid(), 1);
        var reader = new ReadySeries();
        var review = new AssistantSeriesReview(reader, TimeProvider.System);
        var report = (await review.CheckAsync(scope, true, true, default))!;
        var calls = new List<Guid>();
        using var connection = new CancellationTokenSource();
        Task<RequestCommitResponse?> Request(Guid id, bool hideNsfw, CancellationToken token) {
            calls.Add(id);
            if (interrupt && calls.Count == 2) connection.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult<RequestCommitResponse?>(new RequestCommitResponse(null, [
                new RequestCommitItem("", "Episode", RequestCommitOutcome.Requested, id, Guid.NewGuid())
            ]));
        }

        var admin = new Harness(isAdmin: true, review: review, request: Request);
        var card = admin.Add(AssistantActionKind.Request, new AssistantProposalValues(Series: scope)) with { Targets = report.Targets() };
        admin.Proposals.Items[card.Id] = card;
        var result = (await admin.Service.DecideAsync(card.Id, true, connection.Token)).Proposal!;
        Assert.Equal((interrupt ? AssistantProposalStatus.Failed : AssistantProposalStatus.Applied).ToCode(), result.Status);
        Assert.Contains(interrupt ? "1 of 3" : "3 of 3", result.Result);
        Assert.False(result.CanUndo);
        Assert.Equal(AssistantDecisionOutcome.AlreadyDecided, (await admin.Service.DecideAsync(card.Id, true, default)).Outcome);
        Assert.Equal(card.Targets.Take(interrupt ? 2 : 3).Select(item => item.EntityId), calls);
        Assert.Single(admin.Runs.Events);
    }

    private sealed class ReadySeries : IAssistantSeriesReader {
        private readonly AssistantSeriesSnapshot series = new("Series", Enumerable.Range(1, 3).Select(number =>
            new AssistantEpisodeSnapshot(Guid.NewGuid(), "Episode", 1, number, false, false, true, 0, false, "2020-01-01", [])).ToArray());
        public Task<AssistantSeriesSnapshot?> ReadAsync(Guid seriesId, bool hideNsfw, bool includeActivity, CancellationToken cancellationToken) =>
            Task.FromResult<AssistantSeriesSnapshot?>(series);
    }

    private sealed class UnavailableSeries : IAssistantSeriesReader {
        public Task<AssistantSeriesSnapshot?> ReadAsync(Guid seriesId, bool hideNsfw, bool includeActivity, CancellationToken cancellationToken) =>
            Task.FromResult<AssistantSeriesSnapshot?>(null);
    }

    [Fact]
    public async Task UndoingANewCollectionRemovesItAndOnlyOnce() {
        var harness = new Harness();
        var proposal = harness.Add(AssistantActionKind.AddToCollection, new AssistantProposalValues(CollectionTitle: "Rainy day"));
        await harness.Service.DecideAsync(proposal.Id, approve: true, CancellationToken.None);

        var (outcome, view) = await harness.Service.UndoAsync(proposal.Id, CancellationToken.None);
        var (again, _) = await harness.Service.UndoAsync(proposal.Id, CancellationToken.None);

        Assert.Equal(AssistantDecisionOutcome.Decided, outcome);
        Assert.Equal(AssistantProposalStatus.Undone.ToCode(), view!.Status);
        Assert.False(view.CanUndo);
        Assert.Single(harness.Collections.Deleted);
        Assert.Equal(AssistantDecisionOutcome.AlreadyDecided, again);
    }

    [Fact]
    public async Task UndoingAnExistingCollectionRemovesOnlyTitlesItAdded() {
        var harness = new Harness();
        var collectionId = Guid.NewGuid();
        var proposal = harness.Add(AssistantActionKind.AddToCollection, new AssistantProposalValues(CollectionId: collectionId, CollectionTitle: "Mine"));
        var already = Guid.NewGuid();
        harness.Proposals.Items[proposal.Id] = proposal with {
            Targets = [.. proposal.Targets, new AssistantProposalTarget(already, EntityKind.Movie.ToCode(), "Old", null)]
        };
        harness.Collections.Existing.Add(already);
        await harness.Service.DecideAsync(proposal.Id, approve: true, CancellationToken.None);

        await harness.Service.UndoAsync(proposal.Id, CancellationToken.None);

        Assert.Equal(harness.Collections.Inserted, harness.Collections.Removed);
        Assert.Single(harness.Collections.Removed);
        Assert.DoesNotContain(already, harness.Collections.Removed);
    }

    [Fact]
    public async Task OlderCardsCannotDeleteCollectionsWithoutMembershipRecords() {
        var harness = new Harness();
        var card = harness.Add(AssistantActionKind.AddToCollection, new AssistantProposalValues(CollectionTitle: "Later"));
        harness.Proposals.Items[card.Id] = card with {
            Status = AssistantProposalStatus.Applied,
            Undo = new AssistantProposalUndo(CollectionId: Guid.NewGuid(), CreatedCollection: true)
        };
        var (_, view) = await harness.Service.UndoAsync(card.Id, default);
        Assert.Equal(AssistantProposalStatus.Applied.ToCode(), view!.Status);
        Assert.Contains("older card", view.Result);
        Assert.Empty(harness.Collections.Deleted);
    }

    [Fact]
    public async Task AppCommandsRunThroughTheExecutorAndCannotBeUndone() {
        var harness = new Harness();
        var command = new AssistantAppCommand("UpdateSettings", "PUT", "/api/settings", "Update settings.", null);
        var proposal = harness.Add(AssistantActionKind.AppCommand, new AssistantProposalValues(Command: command));

        var (_, view) = await harness.Service.DecideAsync(proposal.Id, approve: true, CancellationToken.None);

        Assert.Equal(command, Assert.Single(harness.Commands.Ran));
        Assert.Equal(AssistantProposalStatus.Applied.ToCode(), view!.Status);
        Assert.False(view.CanUndo);
    }

    [Fact]
    public async Task ARefusedAppCommandIsRecordedAsFailed() {
        var harness = new Harness();
        harness.Commands.Next = new AssistantCommandResult(false, 403, "Administrator access is required.");
        var proposal = harness.Add(AssistantActionKind.AppCommand,
            new AssistantProposalValues(Command: new AssistantAppCommand("DeleteLibraryRoot", "DELETE", "/api/libraries/1", "Delete a library.", null)));

        var (_, view) = await harness.Service.DecideAsync(proposal.Id, approve: true, CancellationToken.None);

        Assert.Equal(AssistantProposalStatus.Failed.ToCode(), view!.Status);
        Assert.Equal("Administrator access is required.", view.Result);
    }

    [Fact]
    public async Task UndoPreservesALaterRatingAndDoesNotStartRestoringTheBatch() {
        var harness = new Harness();
        var card = harness.Add(AssistantActionKind.Rate, new AssistantProposalValues(Rating: 4));
        var before = new AssistantTitleState(card.Targets.Single().EntityId, false, 2, false, 0);
        var other = before with { EntityId = Guid.NewGuid() };
        harness.Proposals.Items[card.Id] = card with {
            Status = AssistantProposalStatus.Applied, Undo = new AssistantProposalUndo([other, before])
        };
        harness.States.Current[other.EntityId] = other with { Rating = 4 };
        harness.States.Current[before.EntityId] = before with { Rating = 5 };
        var (_, result) = await harness.Service.UndoAsync(card.Id, default);
        Assert.Equal(AssistantProposalStatus.Applied.ToCode(), result!.Status);
        Assert.Contains("newer changes", result.Result);
    }

    [Fact]
    public async Task UndoRefusesToOverwriteLaterPlaybackEvenIfWatchedStillMatches() {
        var harness = new Harness();
        var card = harness.Add(AssistantActionKind.SetWatched, new AssistantProposalValues(Watched: false));
        var before = new AssistantTitleState(card.Targets.Single().EntityId, false, null, true, 0);
        harness.Proposals.Items[card.Id] = card with {
            Status = AssistantProposalStatus.Applied, Undo = new AssistantProposalUndo([before])
        };
        harness.States.Current[before.EntityId] = before with { Completed = false, ResumeSeconds = 68 };
        var (_, result) = await harness.Service.UndoAsync(card.Id, default);
        Assert.Equal(AssistantProposalStatus.Applied.ToCode(), result!.Status);
        Assert.Contains("newer changes", result.Result);
    }

    [Fact]
    public async Task ApprovalSkipsAnAlreadyWatchedTitleWithoutCreatingUndo() {
        var harness = new Harness();
        var card = harness.Add(AssistantActionKind.SetWatched, new AssistantProposalValues(Watched: true));
        var id = card.Targets.Single().EntityId;
        harness.States.Current[id] = new AssistantTitleState(id, false, null, true, 45);
        var (_, result) = await harness.Service.DecideAsync(card.Id, true, default);
        Assert.Equal(AssistantProposalStatus.Applied.ToCode(), result!.Status);
        Assert.False(result.CanUndo);
    }

    [Fact]
    public async Task SettingDecisionsRecheckAdministratorAccessAndPreserveLaterEdits() {
        var member = new Harness();
        var admin = new Harness(isAdmin: true);
        var definition = AppSettings.Scan.IntervalMinutes;
        var change = new AssistantSettingChange(definition.Key, definition.GroupLabel, definition.Description, definition.DefaultValue,
            JsonSerializer.SerializeToElement(90), "60", "90", null);
        var values = new AssistantProposalValues(Setting: change);
        var card = admin.Add(AssistantActionKind.SetSetting, values);
        member.Proposals.Items[card.Id] = card;
        Assert.Equal(AssistantDecisionOutcome.AdminRequired, (await member.Service.DecideAsync(card.Id, true, default)).Outcome);
        Assert.Null(member.Settings.Stored);
        var saved = (await admin.Service.DecideAsync(card.Id, true, default)).Proposal!;
        Assert.True(saved.CanUndo);
        Assert.Equal("90", admin.Settings.Stored);
        member.Proposals.Items[card.Id] = admin.Proposals.Items[card.Id];
        Assert.Equal(AssistantDecisionOutcome.AdminRequired, (await member.Service.UndoAsync(card.Id, default)).Outcome);
        var stale = admin.Add(AssistantActionKind.SetSetting, values);
        Assert.Equal(AssistantProposalStatus.Failed.ToCode(), (await admin.Service.DecideAsync(stale.Id, true, default)).Proposal!.Status);
        admin.Settings.Stored = "120";
        var conflict = (await admin.Service.UndoAsync(card.Id, default)).Proposal!;
        Assert.Equal(AssistantProposalStatus.Applied.ToCode(), conflict.Status);
        Assert.Contains("newer value", conflict.Result);
        Assert.Equal("120", admin.Settings.Stored);
        admin.Settings.Stored = "90";
        Assert.Equal(AssistantProposalStatus.Undone.ToCode(), (await admin.Service.UndoAsync(card.Id, default)).Proposal!.Status);
        Assert.Null(admin.Settings.Stored);
    }

    private static readonly AssistantProviderTitle Album = new(
        new ProviderRequestTarget(RequestMediaKind.Album.ToCode(), "musicbrainz", "musicbrainzrelease", "release-1"),
        "MusicBrainz", "Example Album", "Example Artist", 2001, null, null);

    [Theory]
    [InlineData(RequestCommitOutcome.Requested, "Requested. Check Downloads for progress.")]
    [InlineData(RequestCommitOutcome.AlreadyRequested, "Already requested. Check Downloads for progress.")]
    [InlineData(RequestCommitOutcome.AlreadyOwned, "Already in your library. Nothing new was requested.")]
    public async Task ApprovingAProviderTitleReportsWhatHappenedAndLinksTheNewEntity(RequestCommitOutcome outcome, string expected) {
        var entityId = Guid.NewGuid();
        AssistantProviderRequest? sent = null;
        var harness = new Harness(requestProvider: (request, hideNsfw, _) => {
            sent = request;
            Assert.True(hideNsfw);
            return Task.FromResult<RequestCommitResponse?>(new(null, [new("musicbrainzrelease:release-1", "Example Album", outcome, entityId, null)]));
        });
        var card = harness.Add(AssistantActionKind.Request, new AssistantProposalValues(Provider: new AssistantProviderRequest(Album)));

        var (_, result) = await harness.Service.DecideAsync(card.Id, true, default);

        Assert.Equal(Album, sent!.Title);
        Assert.Equal(AssistantProposalStatus.Applied.ToCode(), result!.Status);
        Assert.Equal(expected, result.Result);
        var target = Assert.Single(harness.Proposals.Items[card.Id].Targets);
        Assert.Equal((entityId, EntityKind.AudioLibrary.ToCode()), (target.EntityId, target.Kind));
    }

    [Fact]
    public async Task ProviderRequestsFailWithTheRealReasonAndNeedRequestPermission() {
        var values = new AssistantProposalValues(Provider: new AssistantProviderRequest(Album));
        var gone = new Harness(requestProvider: (_, _, _) => Task.FromResult<RequestCommitResponse?>(null));
        var (_, missing) = await gone.Service.DecideAsync(gone.Add(AssistantActionKind.Request, values).Id, true, default);
        Assert.Equal(AssistantProposalStatus.Failed.ToCode(), missing!.Status);
        Assert.Contains("MusicBrainz no longer lists", missing.Result);

        var rejected = new Harness(requestProvider: (_, _, _) => throw new RequestCommitValidationException("No music library."));
        var (_, reason) = await rejected.Service.DecideAsync(rejected.Add(AssistantActionKind.Request, values).Id, true, default);
        Assert.Equal("No music library.", reason!.Result);

        var member = new Harness(canRequest: false, requestProvider: (_, _, _) => throw new InvalidOperationException("Must not run."));
        Assert.Equal(AssistantDecisionOutcome.Forbidden,
            (await member.Service.DecideAsync(member.Add(AssistantActionKind.Request, values).Id, true, default)).Outcome);
    }

    private sealed class ConditionalSettings : IConditionalSettingWriter {
        public string? Stored { get; set; }

        public Task<bool> TryReplaceAsync(string key, string? expectedJson, string? replacementJson, CancellationToken cancellationToken) {
            if (Stored != expectedJson) return Task.FromResult(false);
            Stored = replacementJson;
            return Task.FromResult(true);
        }
    }

    private sealed class Harness {
        public Harness(Guid? userId = null, bool canRequest = true, bool isAdmin = false,
            AssistantSeriesReview? review = null, AssistantTitleRequest? request = null, AssistantProviderTitleRequest? requestProvider = null) {
            Service = new AssistantProposalService(Proposals, Runs, new NoSignal(), new Person(userId ?? Owner, canRequest, isAdmin),
                null!, Collections, request!, States, Commands, Settings, review ?? new AssistantSeriesReview(new UnavailableSeries(), TimeProvider.System), NullLogger<AssistantProposalService>.Instance,
                requestProviderTitle: requestProvider);
        }

        public MemoryProposals Proposals { get; } = new();
        public RecordingRuns Runs { get; } = new();
        public RecordingCollections Collections { get; } = new();
        public TitleStates States { get; } = new();
        public ConditionalSettings Settings { get; } = new();
        public RecordingCommands Commands { get; } = new();
        public AssistantProposalService Service { get; }

        public AssistantProposal Add(AssistantActionKind action, AssistantProposalValues values) {
            var proposal = new AssistantProposal(Guid.NewGuid(), Guid.NewGuid(), Owner, action, "Proposed",
                [new AssistantProposalTarget(Guid.NewGuid(), EntityKind.Movie.ToCode(), "Up", null)], values, AssistantProposalStatus.Pending, null);
            Proposals.Items[proposal.Id] = proposal;
            return proposal;
        }
    }

    private sealed class MemoryProposals : IAssistantProposalStore {
        public Dictionary<Guid, AssistantProposal> Items { get; } = [];

        public Task AddAsync(AssistantProposal proposal, CancellationToken cancellationToken) {
            Items[proposal.Id] = proposal;
            return Task.CompletedTask;
        }

        public Task<AssistantProposal?> GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Items.GetValueOrDefault(id));

        public Task<bool> TransitionAsync(Guid id, AssistantProposalStatus from, AssistantProposalStatus to, string? result,
            CancellationToken cancellationToken, AssistantProposalUndo? undo = null,
            IReadOnlyList<AssistantProposalTarget>? targets = null) {
            if (!Items.TryGetValue(id, out var proposal) || proposal.Status != from) return Task.FromResult(false);
            Items[id] = proposal with { Status = to, Result = result, Undo = undo ?? proposal.Undo, Targets = targets ?? proposal.Targets };
            return Task.FromResult(true);
        }
    }

    private sealed class RecordingRuns : IAssistantRunStore {
        public List<AssistantRunEventDraft> Events { get; } = [];

        public Task AppendAsync(Guid runId, IReadOnlyList<AssistantRunEventDraft> events, CancellationToken cancellationToken) {
            Events.AddRange(events);
            return Task.CompletedTask;
        }

        public Task<AssistantRunSnapshot?> ClaimNextAsync(string workerId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<int> FailAbandonedAsync(TimeSpan heartbeatTimeout, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task HeartbeatAsync(Guid runId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetStatusAsync(Guid runId, AssistantRunStatus status, string? error, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task CompleteMessageAsync(Guid runId, string text, AssistantRunUsage usage, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> IsCancelRequestedAsync(Guid runId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<AssistantHistoryTurn>> LoadHistoryAsync(Guid conversationId, Guid beforeRunId, int maxTurns, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<AssistantRunState?> GetStateAsync(Guid runId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<AssistantRunEvent>> ReadEventsAsync(Guid runId, long afterSequence, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class RecordingCommands : IAssistantCommandExecutor {
        public List<AssistantAppCommand> Ran { get; } = [];
        public AssistantCommandResult Next { get; set; } = new(true, 200, "Done.");

        public Task<AssistantCommandResult> ExecuteAsync(AssistantAppCommand command, CancellationToken cancellationToken) {
            Ran.Add(command);
            return Task.FromResult(Next);
        }
    }

    private sealed class TitleStates : IAssistantUserStateReader {
        public Dictionary<Guid, AssistantTitleState> Current { get; } = [];
        public Task<IReadOnlyList<AssistantTitleState>> ReadAsync(Guid userId, IReadOnlyCollection<Guid> entityIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AssistantTitleState>>(entityIds.Select(id => Current.GetValueOrDefault(id) ?? new AssistantTitleState(id, false, null, false, 0)).ToArray());
    }

    private sealed class RecordingCollections : ICollectionCommandService {
        public List<string> Created { get; } = [];
        public List<Guid> Added { get; } = [];
        public List<Guid> Deleted { get; } = [];
        public List<Guid> Removed { get; } = [];
        public HashSet<Guid> Existing { get; } = [];

        public List<Guid> Inserted { get; } = [];

        public Task<bool> DeleteUnchangedAsync(Guid collectionId, CollectionAddition addition, CancellationToken cancellationToken) {
            Assert.Equal(Inserted, addition.ItemIds);
            Deleted.Add(collectionId);
            return Task.FromResult(true);
        }

        public Task<CollectionWriteResult> CreateAsync(CollectionWriteRequest request, CancellationToken cancellationToken) {
            Created.Add(request.Title);
            var card = new EntityCard {
                Id = Guid.NewGuid(), Kind = EntityKind.Collection, Title = request.Title, ParentEntityId = null, SortOrder = null,
                Capabilities = [], ChildrenByKind = [], Relationships = []
            };
            return Task.FromResult(new CollectionWriteResult(CollectionCommandStatus.Succeeded, card));
        }

        public Task<CollectionCountResult> AddItemsAsync(Guid collectionId, CollectionAddItemsRequest request, CancellationToken cancellationToken) {
            Added.AddRange(request.Items.Select(item => item.EntityId));
            Inserted.AddRange(request.Items.Where(item => !Existing.Contains(item.EntityId)).Select(_ => Guid.NewGuid()));
            return Task.FromResult(new CollectionCountResult(CollectionCommandStatus.Succeeded, Inserted.Count) {
                Addition = new CollectionAddition(Inserted, DateTimeOffset.UnixEpoch)
            });
        }

        public Task<CollectionWriteResult> UpdateAsync(Guid collectionId, CollectionWriteRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<CollectionCommandResult> DeleteAsync(Guid collectionId, CancellationToken cancellationToken) {
            Deleted.Add(collectionId);
            return Task.FromResult(new CollectionCommandResult(CollectionCommandStatus.Succeeded));
        }

        public Task<CollectionCountResult> RemoveItemsAsync(Guid collectionId, CollectionRemoveItemsRequest request, CancellationToken cancellationToken) {
            Assert.Null(request.EntityIds);
            Removed.AddRange(request.ItemIds ?? []);
            return Task.FromResult(new CollectionCountResult(CollectionCommandStatus.Succeeded, request.ItemIds?.Count ?? 0));
        }
        public Task<CollectionCountResult> ReorderItemsAsync(Guid collectionId, CollectionReorderItemsRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<CollectionRulePreviewResponse?> PreviewRulesAsync(CollectionRulePreviewRequest request, bool hideNsfw, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<CollectionRefreshResponse?> RefreshAsync(Guid collectionId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class NoSignal : IAssistantRunSignal {
        public Task NotifyQueuedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task NotifyChangedAsync(Guid runId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task WaitForQueuedAsync(TimeSpan timeout, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task WaitForChangeAsync(Guid runId, TimeSpan timeout, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class Person(Guid userId, bool canRequest, bool isAdmin) : ICurrentUserContext {
        public bool IsAuthenticated => true;
        public bool IsSystem => false;
        public Guid UserId { get; } = userId;
        public Guid SessionId { get; } = Guid.NewGuid();
        public string Username => "member";
        public UserRole Role => IsAdmin ? UserRole.Admin : UserRole.Member;
        public bool IsAdmin => isAdmin;
        public bool AllowNsfw => false;
        public bool CanCreateLibraries => false;
        public bool CanRequestContent { get; } = canRequest;
        public ValueTask<IReadOnlySet<Guid>?> GetAllowedLibraryRootIdsAsync(CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlySet<Guid>?>(null);
    }
}
