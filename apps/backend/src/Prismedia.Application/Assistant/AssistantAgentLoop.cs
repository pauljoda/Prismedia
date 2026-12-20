using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Prismedia.Application.Assistant.Moments;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>
/// Runs one assistant turn. The model plans and writes; this loop owns every boundary: which tools
/// are offered, whether a call may run, budgets, what may leave the server, citation checks, and
/// the event log that clients stream. Without a configured model it still answers from
/// deterministic search, so the library stays searchable with no AI provider at all.
/// </summary>
public sealed class AssistantAgentLoop(
    IAssistantRunStore runs,
    IAssistantRunSignal signal,
    IAssistantModelResolver models,
    AssistantToolRegistry tools,
    IAssistantCatalogReader catalog,
    TimeProvider clock,
    ILogger<AssistantAgentLoop> logger) {
    private const int HistoryTurns = 6;
    private static readonly TimeSpan ToolTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan FlushInterval = TimeSpan.FromMilliseconds(150);

    /// <summary>Executes <paramref name="run"/> to a terminal state. Never throws for run failures; it records them.</summary>
    public async Task ExecuteAsync(AssistantRunSnapshot run, AssistantRunAuthority authority, CancellationToken cancellationToken) {
        var started = Stopwatch.StartNew();
        var writer = new EventWriter(run.RunId, runs, signal, clock);
        var usage = AssistantRunUsage.None;
        var egressSent = new HashSet<AssistantEgressCategory>();
        AssistantModelProfile? profile = null;
        try {
            await writer.StatusAsync(AssistantRunStatus.Running, null, cancellationToken);
            var resolved = run.Selection is { } selection
                ? await models.ResolveAsync(AssistantModelRole.Chat, selection, cancellationToken)
                    ?? throw new AssistantRunException("The model chosen for this conversation is no longer available. Choose another model.")
                : await models.ResolveAsync(AssistantModelRole.Chat, cancellationToken);
            profile = resolved?.Profile;
            var context = new AssistantToolContext(run.RunId, run.UserId, authority, run.HideNsfw, run.ContextEntityId,
                resolved?.Profile.Egress ?? new HashSet<AssistantEgressCategory>());

            string answer;
            if (resolved is null) {
                answer = await AnswerWithoutModelAsync(run, context, writer, cancellationToken);
                usage = usage with { ToolCalls = 1 };
            } else if (!resolved.Profile.Egress.Contains(AssistantEgressCategory.Metadata)) {
                throw new AssistantRunException(
                    $"{resolved.Profile.ProviderName} is not allowed to receive library metadata. An administrator can allow it in Assistant settings.");
            } else {
                (answer, usage) = await AnswerWithModelAsync(run, authority, resolved, context, writer, egressSent, started, cancellationToken);
            }

            var (validated, fabricated) = AssistantCitations.Validate(answer, context.IsRecorded);
            if (fabricated > 0) {
                logger.LogWarning("Run {RunId} cited {Count} references that no tool returned.", run.RunId, fabricated);
                await writer.ErrorAsync($"{fabricated} citation(s) did not match recorded evidence and were marked unverified.", cancellationToken);
            }
            usage = usage with { Elapsed = started.Elapsed };
            await writer.UsageAsync(usage, profile, egressSent, cancellationToken);
            await runs.CompleteMessageAsync(run.RunId, validated, usage, cancellationToken);
            await writer.StatusAsync(AssistantRunStatus.Completed, null, cancellationToken);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            await Finish(writer, AssistantRunStatus.Cancelled, "Cancelled.", usage, profile, egressSent, started);
        } catch (AssistantRunException exception) {
            await Finish(writer, AssistantRunStatus.Failed, exception.Message, usage, profile, egressSent, started);
        } catch (Exception exception) {
            logger.LogError(exception, "Assistant run {RunId} failed.", run.RunId);
            await Finish(writer, AssistantRunStatus.Failed, ProviderMessage(exception), usage, profile, egressSent, started);
        }
    }

    private async Task Finish(
        EventWriter writer,
        AssistantRunStatus status,
        string message,
        AssistantRunUsage usage,
        AssistantModelProfile? profile,
        IReadOnlySet<AssistantEgressCategory> egressSent,
        Stopwatch started) {
        // Terminal bookkeeping must survive the run's own cancellation.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await writer.FlushTextAsync(timeout.Token);
        await writer.UsageAsync(usage with { Elapsed = started.Elapsed }, profile, egressSent, timeout.Token);
        await runs.CompleteMessageAsync(writer.RunId, writer.Text, usage, timeout.Token);
        await writer.StatusAsync(status, message, timeout.Token);
    }

    /// <summary>
    /// Explains a provider failure without leaking internals. SDKs wrap transport errors
    /// (retry aggregates, client result exceptions), so the cause chain is searched.
    /// </summary>
    internal static string ProviderMessage(Exception exception) {
        foreach (var cause in Causes(exception)) {
            switch (cause) {
                case HttpRequestException { StatusCode: { } status }:
                    return $"The model provider returned an error ({(int)status}). Check the model name and API key in Assistant settings.";
                case HttpRequestException http:
                    return $"The model provider could not be reached: {http.Message}";
                case TimeoutException or TaskCanceledException:
                    return "The model provider did not respond in time.";
            }
            if (cause.GetType().GetProperty("Status")?.GetValue(cause) is int code && code >= 400) {
                return $"The model provider returned an error ({code}). Check the model name and API key in Assistant settings.";
            }
        }
        return "The assistant stopped because of an unexpected error. Details are in the server log.";
    }

    private static IEnumerable<Exception> Causes(Exception exception) {
        var pending = new Stack<Exception>([exception]);
        while (pending.Count > 0) {
            var current = pending.Pop();
            yield return current;
            if (current is AggregateException aggregate) {
                foreach (var inner in aggregate.InnerExceptions) pending.Push(inner);
            } else if (current.InnerException is { } inner) {
                pending.Push(inner);
            }
        }
    }

    /// <summary>Answers from deterministic moment search when no provider is configured.</summary>
    private async Task<string> AnswerWithoutModelAsync(
        AssistantRunSnapshot run,
        AssistantToolContext context,
        EventWriter writer,
        CancellationToken cancellationToken) {
        var tool = tools.Find(AssistantToolKind.SearchMoments.ToCode())
            ?? throw new AssistantRunException("Moment search is unavailable.");
        var scope = run.ContextEntityId is { } entityId && await catalog.GetAsync(entityId, run.HideNsfw, cancellationToken) is { } facts
            ? facts.SeriesId ?? (facts.Kind == EntityKind.VideoSeries.ToCode() ? facts.Id : null)
            : null;
        var input = JsonSerializer.SerializeToElement(new { question = run.Prompt, scopeEntityId = scope }, AssistantJson.Options);
        var outcome = await InvokeToolAsync(tool, "search-0", input, context, writer, cancellationToken);
        var candidates = outcome.Output.TryGetProperty("candidates", out var list) ? list.GetArrayLength() : 0;
        var answer = candidates == 0
            ? "No dialogue, overview or title in your library matched. No AI model is configured, so this was a direct text search."
            : "Direct text matches, best first. No AI model is configured, so the question was not interpreted.";
        await writer.TextAsync(answer, cancellationToken);
        await writer.FlushTextAsync(cancellationToken);
        return answer;
    }

    private async Task<(string Answer, AssistantRunUsage Usage)> AnswerWithModelAsync(
        AssistantRunSnapshot run,
        AssistantRunAuthority authority,
        ResolvedAssistantModel resolved,
        AssistantToolContext context,
        EventWriter writer,
        HashSet<AssistantEgressCategory> egressSent,
        Stopwatch started,
        CancellationToken cancellationToken) {
        var offered = tools.OfferedTo(authority);
        var specs = offered.Select(tool => new AssistantToolSpec(tool.Descriptor.Kind.ToCode(), tool.Descriptor.Description, tool.Descriptor.Schema)).ToArray();
        var messages = new List<AssistantModelMessage>();
        if (run.ConversationId is { } conversationId) {
            var history = await runs.LoadHistoryAsync(conversationId, run.RunId, HistoryTurns, cancellationToken);
            context.PriorRuns = history.Reverse().Select(turn => turn.RunId).ToArray();
            foreach (var turn in history) {
                messages.Add(new AssistantUserMessage(turn.UserText));
                var reply = turn.AssistantText;
                if (turn.Cards.Count > 0) {
                    var decisions = turn.Cards.Select((card, index) => $"{index + 1}. {card.Action.ToCode()} ({card.Status.ToCode()})");
                    reply += "\nPrismedia card states in order: " + string.Join(", ", decisions);
                }
                if (!string.IsNullOrWhiteSpace(reply)) messages.Add(new AssistantReplyMessage(reply, []));
            }
        }
        messages.Add(new AssistantUserMessage(run.Prompt));
        var system = AssistantPrompts.System(DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), await DescribeContextAsync(run, cancellationToken));
        egressSent.Add(AssistantEgressCategory.Metadata);

        var usage = AssistantRunUsage.None;
        var answer = new StringBuilder();
        while (true) {
            cancellationToken.ThrowIfCancellationRequested();
            if (run.Budget.Exceeded(usage with { Elapsed = started.Elapsed }) is { } exhausted) throw new AssistantRunException(exhausted);

            var text = new StringBuilder();
            var calls = new List<AssistantToolCallRequest>();
            usage = usage with { ModelCalls = usage.ModelCalls + 1 };
            await foreach (var update in resolved.Chat.StreamAsync(new AssistantModelRequest(system, messages, specs), cancellationToken)) {
                switch (update) {
                    case AssistantTextDelta delta:
                        text.Append(delta.Text);
                        await writer.TextAsync(delta.Text, cancellationToken);
                        break;
                    case AssistantToolCallUpdate call:
                        calls.Add(call.Call);
                        break;
                    case AssistantUsageUpdate reported:
                        usage = usage with { InputTokens = usage.InputTokens + reported.InputTokens, OutputTokens = usage.OutputTokens + reported.OutputTokens };
                        break;
                }
            }
            await writer.FlushTextAsync(cancellationToken);
            answer.Append(text);
            if (calls.Count == 0) break;

            writer.NewSegment();
            if (text.Length > 0) answer.Append("\n\n");
            messages.Add(new AssistantReplyMessage(text.ToString(), calls));
            foreach (var call in calls) {
                if (run.Budget.Exceeded(usage with { Elapsed = started.Elapsed }) is { } limit) throw new AssistantRunException(limit);
                usage = usage with { ToolCalls = usage.ToolCalls + 1 };
                var result = await DispatchAsync(call, offered, authority, context, writer, cancellationToken);
                if (context.Egress.Contains(AssistantEgressCategory.TranscriptExcerpts) && call.Name is var name &&
                    (name == AssistantToolKind.SearchMoments.ToCode() || name == AssistantToolKind.ReadTranscript.ToCode())) {
                    egressSent.Add(AssistantEgressCategory.TranscriptExcerpts);
                }
                messages.Add(new AssistantToolResultMessage(call.CallId, call.Name, AssistantPrompts.Untrusted(call.Name, result)));
            }
            await runs.HeartbeatAsync(run.RunId, cancellationToken);
        }
        return (answer.ToString().Trim(), usage);
    }

    /// <summary>Checks policy and runs one model-requested call, returning the observation text for the model.</summary>
    private async Task<string> DispatchAsync(
        AssistantToolCallRequest call,
        IReadOnlyList<IAssistantTool> offered,
        AssistantRunAuthority authority,
        AssistantToolContext context,
        EventWriter writer,
        CancellationToken cancellationToken) {
        var tool = offered.FirstOrDefault(candidate => candidate.Descriptor.Kind.ToCode() == call.Name);
        if (tool is null) {
            await writer.ToolCallAsync(call.CallId, call.Name, call.Arguments, cancellationToken);
            await writer.ToolResultAsync(call.CallId, call.Name, AssistantToolOutcome.Failed("Unknown tool."), cancellationToken);
            return $"There is no tool named {call.Name}.";
        }
        var decision = AssistantToolPolicy.Decide(tool.Descriptor.Risk, tool.Descriptor.AdminOnly, authority);
        var proposes = decision == AssistantToolDecision.RequireApproval && AssistantToolPolicy.OnlyProposes(tool.Descriptor.Risk);
        if (decision != AssistantToolDecision.Allow && !proposes) {
            var refused = AssistantToolOutcome.Failed(decision == AssistantToolDecision.RequireApproval
                ? "This action needs a person's approval and cannot run from chat. Describe the proposed change instead."
                : "This tool is not permitted for this person.");
            await writer.ToolCallAsync(call.CallId, call.Name, call.Arguments, cancellationToken);
            await writer.ToolResultAsync(call.CallId, call.Name, refused, cancellationToken);
            return refused.ModelText;
        }
        var outcome = await InvokeToolAsync(tool, call.CallId, call.Arguments, context, writer, cancellationToken);
        return outcome.ModelText;
    }

    private async Task<AssistantToolOutcome> InvokeToolAsync(
        IAssistantTool tool,
        string callId,
        JsonElement arguments,
        AssistantToolContext context,
        EventWriter writer,
        CancellationToken cancellationToken) {
        var name = tool.Descriptor.Kind.ToCode();
        await writer.ToolCallAsync(callId, name, arguments, cancellationToken);
        var before = context.Evidence.Count;
        var proposedBefore = context.Proposals.Count;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ToolTimeout);
        AssistantToolOutcome outcome;
        try {
            outcome = await tool.InvokeAsync(arguments, context, timeout.Token);
        } catch (AssistantRunException exception) {
            outcome = AssistantToolOutcome.Failed(exception.Message);
        } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            outcome = AssistantToolOutcome.Failed("The tool took too long and was stopped.");
        } catch (Exception exception) when (exception is not OperationCanceledException) {
            logger.LogWarning(exception, "Assistant tool {Tool} failed in run {RunId}.", name, context.RunId);
            outcome = AssistantToolOutcome.Failed("The tool failed. Try a different approach.");
        }
        foreach (var evidence in context.Evidence.Skip(before)) await writer.EvidenceAsync(evidence, cancellationToken);
        await writer.ToolResultAsync(callId, name, outcome, cancellationToken);
        foreach (var proposal in context.Proposals.Skip(proposedBefore)) await writer.ProposalAsync(proposal, cancellationToken);
        return outcome;
    }

    /// <summary>Describes the on-screen Entity from Prismedia's own records, for the system prompt.</summary>
    private async Task<string?> DescribeContextAsync(AssistantRunSnapshot run, CancellationToken cancellationToken) {
        if (run.ContextEntityId is not { } entityId || await catalog.GetAsync(entityId, run.HideNsfw, cancellationToken) is not { } facts) {
            return null;
        }
        var description = new StringBuilder($"- {facts.Kind} \"{facts.Title}\" (id {facts.Id})");
        if (facts.SeriesTitle is not null) description.Append($" in series \"{facts.SeriesTitle}\" (id {facts.SeriesId})");
        if (facts.SeasonNumber is not null || facts.EpisodeNumber is not null) {
            description.Append(CultureInfo.InvariantCulture, $", season {facts.SeasonNumber?.ToString() ?? "?"} episode {facts.EpisodeNumber?.ToString() ?? "?"}");
        }
        if (run.ContextPositionSeconds is { } position) {
            description.Append(CultureInfo.InvariantCulture, $"; playback is at {TimeSpan.FromSeconds(position):h\\:mm\\:ss}");
        }
        return description.ToString();
    }

    /// <summary>Buffers streamed text into coarse events and appends everything else immediately.</summary>
    private sealed class EventWriter(Guid runId, IAssistantRunStore runs, IAssistantRunSignal signal, TimeProvider clock) {
        private readonly StringBuilder _pending = new();
        private readonly StringBuilder _all = new();
        private DateTimeOffset _lastFlush = clock.GetUtcNow();
        private int _segment;

        public Guid RunId => runId;
        public string Text => _all.ToString().Trim();
        private string SegmentId => $"t{_segment}";

        public void NewSegment() {
            _segment++;
            if (_all.Length > 0) _all.Append("\n\n");
        }

        public async Task TextAsync(string delta, CancellationToken token) {
            _pending.Append(delta);
            _all.Append(delta);
            if (_pending.Length >= 64 || clock.GetUtcNow() - _lastFlush >= FlushInterval) await FlushTextAsync(token);
        }

        public async Task FlushTextAsync(CancellationToken token) {
            if (_pending.Length == 0) return;
            var delta = _pending.ToString();
            _pending.Clear();
            _lastFlush = clock.GetUtcNow();
            await AppendAsync(AssistantRunEventDraft.Of(AssistantEventKind.Text, new AssistantTextEvent(SegmentId, delta)), token);
        }

        public Task StatusAsync(AssistantRunStatus status, string? message, CancellationToken token) => AppendStatusAsync(status, message, token);

        public Task ErrorAsync(string message, CancellationToken token) =>
            AppendAsync(AssistantRunEventDraft.Of(AssistantEventKind.Error, new AssistantErrorEvent(message)), token);

        public async Task ToolCallAsync(string callId, string tool, JsonElement input, CancellationToken token) {
            await FlushTextAsync(token);
            await AppendAsync(AssistantRunEventDraft.Of(AssistantEventKind.ToolCall, new AssistantToolCallEvent(callId, tool, input)), token);
        }

        public Task ToolResultAsync(string callId, string tool, AssistantToolOutcome outcome, CancellationToken token) =>
            AppendAsync(AssistantRunEventDraft.Of(AssistantEventKind.ToolResult,
                new AssistantToolResultEvent(callId, tool, outcome.Output, outcome.Error, outcome.TitleIds)), token);

        public Task ProposalAsync(Contracts.Assistant.AssistantProposalView proposal, CancellationToken token) =>
            AppendAsync(AssistantRunEventDraft.Of(AssistantEventKind.Proposal, new AssistantProposalEvent(proposal)), token);

        public Task EvidenceAsync(Contracts.Assistant.AssistantEvidenceView evidence, CancellationToken token) =>
            AppendAsync(AssistantRunEventDraft.Of(AssistantEventKind.Evidence, new AssistantEvidenceEvent(evidence)), token);

        public Task UsageAsync(AssistantRunUsage usage, AssistantModelProfile? profile, IReadOnlySet<AssistantEgressCategory> egress, CancellationToken token) =>
            AppendAsync(AssistantRunEventDraft.Of(AssistantEventKind.Usage, new AssistantUsageEvent(
                usage.ModelCalls, usage.ToolCalls, usage.InputTokens, usage.OutputTokens, profile?.ProviderName, profile?.Model,
                egress.Select(category => category.ToCode()).Order(StringComparer.Ordinal).ToArray())), token);

        private async Task AppendStatusAsync(AssistantRunStatus status, string? message, CancellationToken token) {
            await FlushTextAsync(token);
            await runs.SetStatusAsync(runId, status, status == AssistantRunStatus.Failed ? message : null, token);
            await AppendAsync(AssistantRunEventDraft.Of(AssistantEventKind.Status, new AssistantStatusEvent(status.ToCode(), message)), token);
        }

        private async Task AppendAsync(AssistantRunEventDraft draft, CancellationToken token) {
            await runs.AppendAsync(runId, [draft], token);
            await signal.NotifyChangedAsync(runId, token);
        }
    }
}

/// <summary>A run failure whose message is safe and useful to show the person.</summary>
public sealed class AssistantRunException(string message) : Exception(message);
