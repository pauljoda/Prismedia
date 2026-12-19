using Microsoft.Extensions.Logging.Abstractions;
using Prismedia.Application.Assistant;
using Prismedia.Application.Collections;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Collections;
using Prismedia.Contracts.Entities;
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

    private sealed class Harness {
        public Harness(Guid? userId = null, bool canRequest = true) {
            // Entity and request services are never reached by these paths.
            Service = new AssistantProposalService(Proposals, Runs, new NoSignal(), new Person(userId ?? Owner, canRequest),
                null!, Collections, null!, NullLogger<AssistantProposalService>.Instance);
        }

        public MemoryProposals Proposals { get; } = new();
        public RecordingRuns Runs { get; } = new();
        public RecordingCollections Collections { get; } = new();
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

        public Task<bool> TransitionAsync(Guid id, AssistantProposalStatus from, AssistantProposalStatus to, string? result, CancellationToken cancellationToken) {
            if (!Items.TryGetValue(id, out var proposal) || proposal.Status != from) return Task.FromResult(false);
            Items[id] = proposal with { Status = to, Result = result };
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

    private sealed class RecordingCollections : ICollectionCommandService {
        public List<string> Created { get; } = [];
        public List<Guid> Added { get; } = [];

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
            return Task.FromResult(new CollectionCountResult(CollectionCommandStatus.Succeeded, request.Items.Count));
        }

        public Task<CollectionWriteResult> UpdateAsync(Guid collectionId, CollectionWriteRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<CollectionCommandResult> DeleteAsync(Guid collectionId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<CollectionCountResult> RemoveItemsAsync(Guid collectionId, CollectionRemoveItemsRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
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

    private sealed class Person(Guid userId, bool canRequest) : ICurrentUserContext {
        public bool IsAuthenticated => true;
        public bool IsSystem => false;
        public Guid UserId { get; } = userId;
        public Guid SessionId { get; } = Guid.NewGuid();
        public string Username => "member";
        public UserRole Role => UserRole.Member;
        public bool IsAdmin => false;
        public bool AllowNsfw => false;
        public bool CanCreateLibraries => false;
        public bool CanRequestContent { get; } = canRequest;
        public ValueTask<IReadOnlySet<Guid>?> GetAllowedLibraryRootIdsAsync(CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlySet<Guid>?>(null);
    }
}
