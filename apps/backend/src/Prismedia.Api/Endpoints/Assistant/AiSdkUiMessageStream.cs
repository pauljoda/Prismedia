using System.Text.Json;
using System.Text.Json.Nodes;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Api.Endpoints.Assistant;

/// <summary>
/// Vocabulary of the AI SDK UI message stream protocol v1 (ai 7.x), which web and native clients
/// consume. This class is the only place these wire names appear.
/// </summary>
internal static class AiSdkUiStreamProtocol {
    // prism-vocab: external — AI SDK UI message stream v1 header and chunk/part type names.
    public const string HeaderName = "x-vercel-ai-ui-message-stream";
    public const string HeaderValue = "v1";
    public const string Done = "[DONE]";
    public const string Start = "start";
    public const string Finish = "finish";
    public const string Error = "error";
    public const string TextStart = "text-start";
    public const string TextDelta = "text-delta";
    public const string TextEnd = "text-end";
    public const string ToolInputAvailable = "tool-input-available";
    public const string ToolOutputAvailable = "tool-output-available";
    public const string ToolOutputError = "tool-output-error";
    public const string StartStep = "start-step";
    public const string FinishStep = "finish-step";
    public const string TextPart = "text";
    public const string StepStartPart = "step-start";
    public const string ToolPartPrefix = "tool-";
    public const string FinishStop = "stop";
    public const string FinishError = "error";
    public const string FinishOther = "other";
    public const string StateDone = "done";
    public const string StateOutputAvailable = "output-available";
    public const string StateOutputError = "output-error";
    public const string StateInputAvailable = "input-available";

    /// <summary>Prismedia data part carrying one piece of evidence, keyed by its reference.</summary>
    public const string EvidencePart = "data-evidence";

    /// <summary>Prismedia data part carrying run status and usage, updated in place.</summary>
    public const string RunPart = "data-run";

    /// <summary>Prismedia data part carrying a non-fatal notice, such as unverified citations.</summary>
    public const string NoticePart = "data-notice";

    /// <summary>An action the assistant proposed; a later decision replaces it by id.</summary>
    public const string ProposalPart = "data-proposal";
}

/// <summary>Run status and usage as clients see them in the <c>data-run</c> part.</summary>
internal sealed record AssistantRunPartData(
    Guid RunId,
    string Status,
    string? Message,
    string? Provider,
    string? Model,
    int? ModelCalls,
    int? ToolCalls,
    long? InputTokens,
    long? OutputTokens,
    IReadOnlyList<string>? EgressSent,
    decimal? EstimatedUsd = null, bool Incomplete = false, AssistantSpend? Previous = null, bool UsesChatGptPlan = false);

/// <summary>
/// Projects Prismedia's run event log into AI SDK stream chunks (live) or message parts
/// (history). Both projections come from one fold so a reloaded conversation renders exactly as
/// it streamed.
/// </summary>
internal sealed class AiSdkUiMessageProjector(Guid runId) {
    private string? _openText;
    private bool _stepOpen;
    private AssistantRunPartData _run = new(runId, AssistantRunStatus.Queued.ToCode(), null, null, null, null, null, null, null, null);

    /// <summary>Whether the projected events reached a terminal status.</summary>
    public bool Finished { get; private set; }

    /// <summary>The terminal status, once finished.</summary>
    public AssistantRunStatus? FinalStatus { get; private set; }

    /// <summary>The <c>start</c> chunk for a live stream.</summary>
    public JsonObject StartChunk(Guid messageId, Guid? conversationId) => new() {
        ["type"] = AiSdkUiStreamProtocol.Start,
        ["messageId"] = messageId.ToString(),
        ["messageMetadata"] = new JsonObject { ["conversationId"] = conversationId?.ToString(), ["runId"] = runId.ToString() }
    };

    /// <summary>Converts one event into zero or more stream chunks.</summary>
    public IEnumerable<JsonObject> Chunks(AssistantRunEvent item) {
        switch (item.Kind) {
            case AssistantEventKind.Text: {
                var text = item.Payload.Deserialize<AssistantTextEvent>(AssistantJson.Options)!;
                foreach (var chunk in OpenStep()) yield return chunk;
                if (_openText != text.SegmentId) {
                    foreach (var chunk in CloseText()) yield return chunk;
                    _openText = text.SegmentId;
                    yield return new JsonObject { ["type"] = AiSdkUiStreamProtocol.TextStart, ["id"] = text.SegmentId };
                }
                yield return new JsonObject { ["type"] = AiSdkUiStreamProtocol.TextDelta, ["id"] = text.SegmentId, ["delta"] = text.Delta };
                break;
            }
            case AssistantEventKind.ToolCall: {
                var call = item.Payload.Deserialize<AssistantToolCallEvent>(AssistantJson.Options)!;
                foreach (var chunk in CloseText()) yield return chunk;
                foreach (var chunk in OpenStep()) yield return chunk;
                yield return new JsonObject {
                    ["type"] = AiSdkUiStreamProtocol.ToolInputAvailable, ["toolCallId"] = call.ToolCallId, ["toolName"] = call.Tool,
                    ["input"] = JsonNode.Parse(call.Input.GetRawText())
                };
                break;
            }
            case AssistantEventKind.ToolResult: {
                var result = item.Payload.Deserialize<AssistantToolResultEvent>(AssistantJson.Options)!;
                yield return result.Error is { } error
                    ? new JsonObject { ["type"] = AiSdkUiStreamProtocol.ToolOutputError, ["toolCallId"] = result.ToolCallId, ["errorText"] = error }
                    : new JsonObject {
                        ["type"] = AiSdkUiStreamProtocol.ToolOutputAvailable, ["toolCallId"] = result.ToolCallId,
                        ["output"] = JsonNode.Parse(result.Output.GetRawText())
                    };
                break;
            }
            case AssistantEventKind.Evidence: {
                var evidence = item.Payload.Deserialize<AssistantEvidenceEvent>(AssistantJson.Options)!.Evidence;
                yield return new JsonObject {
                    ["type"] = AiSdkUiStreamProtocol.EvidencePart, ["id"] = evidence.Ref,
                    ["data"] = JsonSerializer.SerializeToNode(evidence, AssistantJson.Options)
                };
                break;
            }
            case AssistantEventKind.Proposal:
            case AssistantEventKind.Decision: {
                var proposal = item.Payload.Deserialize<AssistantProposalEvent>(AssistantJson.Options)!.Proposal;
                yield return new JsonObject {
                    ["type"] = AiSdkUiStreamProtocol.ProposalPart, ["id"] = proposal.Id.ToString(),
                    ["data"] = JsonSerializer.SerializeToNode(proposal, AssistantJson.Options)
                };
                break;
            }
            case AssistantEventKind.AttachmentReceipt: {
                var names = item.Payload.Deserialize<string[]>(AssistantJson.Options)!;
                yield return new JsonObject {
                    ["type"] = AiSdkUiStreamProtocol.NoticePart, ["id"] = $"files-{item.Sequence}",
                    ["data"] = new JsonObject { ["message"] = "Attached · " + string.Join(" · ", names) }
                };
                break;
            }
            case AssistantEventKind.Error: {
                var error = item.Payload.Deserialize<AssistantErrorEvent>(AssistantJson.Options)!;
                yield return new JsonObject {
                    ["type"] = AiSdkUiStreamProtocol.NoticePart, ["id"] = $"notice-{item.Sequence}",
                    ["data"] = new JsonObject { ["message"] = error.Message }
                };
                break;
            }
            case AssistantEventKind.PriorUsage:
                _run = _run with { Previous = item.Payload.Deserialize<AssistantSpend>(AssistantJson.Options) };
                yield return RunChunk();
                break;
            case AssistantEventKind.Usage: {
                var usage = item.Payload.Deserialize<AssistantUsageEvent>(AssistantJson.Options)!;
                _run = _run with {
                    Provider = usage.Provider, Model = usage.Model, ModelCalls = usage.ModelCalls, ToolCalls = usage.ToolCalls,
                    InputTokens = usage.InputTokens, OutputTokens = usage.OutputTokens, EgressSent = usage.EgressSent,
                    EstimatedUsd = usage.EstimatedUsd, Incomplete = usage.Incomplete, UsesChatGptPlan = usage.UsesChatGptPlan
                };
                yield return RunChunk();
                break;
            }
            case AssistantEventKind.Status: {
                var status = item.Payload.Deserialize<AssistantStatusEvent>(AssistantJson.Options)!;
                _run = _run with { Status = status.Status, Message = status.Message };
                yield return RunChunk();
                Finished = false;
                FinalStatus = null;
                if (status.Status.TryDecodeAs<AssistantRunStatus>(out var decoded) &&
                    decoded is AssistantRunStatus.Paused or AssistantRunStatus.Completed or AssistantRunStatus.Failed or AssistantRunStatus.Cancelled) {
                    Finished = true;
                    FinalStatus = decoded;
                }
                break;
            }
        }
    }

    /// <summary>Chunks that close any open text and step before <c>finish</c>.</summary>
    public IEnumerable<JsonObject> Close() {
        foreach (var chunk in CloseText()) yield return chunk;
        if (_stepOpen) {
            _stepOpen = false;
            yield return new JsonObject { ["type"] = AiSdkUiStreamProtocol.FinishStep };
        }
        if (FinalStatus == AssistantRunStatus.Failed) {
            yield return new JsonObject { ["type"] = AiSdkUiStreamProtocol.Error, ["errorText"] = _run.Message ?? "The assistant stopped." };
        }
        yield return new JsonObject {
            ["type"] = AiSdkUiStreamProtocol.Finish,
            ["finishReason"] = FinalStatus switch {
                AssistantRunStatus.Completed => AiSdkUiStreamProtocol.FinishStop,
                AssistantRunStatus.Failed => AiSdkUiStreamProtocol.FinishError,
                _ => AiSdkUiStreamProtocol.FinishOther
            }
        };
    }

    /// <summary>
    /// Folds a run's full log into UIMessage parts for history, matching what the live stream
    /// produced on the client.
    /// </summary>
    public static IReadOnlyList<JsonElement> Parts(Guid runId, IReadOnlyList<AssistantRunEvent> events) {
        var parts = new List<JsonObject>();
        var tools = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var data = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        JsonObject? text = null;
        string? textId = null;
        var projector = new AiSdkUiMessageProjector(runId);
        foreach (var item in events) {
            foreach (var chunk in projector.Chunks(item)) {
                var type = chunk["type"]!.GetValue<string>();
                switch (type) {
                    case AiSdkUiStreamProtocol.StartStep:
                        parts.Add(new JsonObject { ["type"] = AiSdkUiStreamProtocol.StepStartPart });
                        break;
                    case AiSdkUiStreamProtocol.TextStart:
                        textId = chunk["id"]!.GetValue<string>();
                        text = new JsonObject { ["type"] = AiSdkUiStreamProtocol.TextPart, ["text"] = string.Empty, ["state"] = AiSdkUiStreamProtocol.StateDone };
                        parts.Add(text);
                        break;
                    case AiSdkUiStreamProtocol.TextDelta when text is not null && chunk["id"]!.GetValue<string>() == textId:
                        text["text"] = text["text"]!.GetValue<string>() + chunk["delta"]!.GetValue<string>();
                        break;
                    case AiSdkUiStreamProtocol.ToolInputAvailable: {
                        var id = chunk["toolCallId"]!.GetValue<string>();
                        var part = new JsonObject {
                            ["type"] = AiSdkUiStreamProtocol.ToolPartPrefix + chunk["toolName"]!.GetValue<string>(),
                            ["toolCallId"] = id, ["state"] = AiSdkUiStreamProtocol.StateInputAvailable, ["input"] = chunk["input"]?.DeepClone()
                        };
                        tools[id] = part;
                        parts.Add(part);
                        break;
                    }
                    case AiSdkUiStreamProtocol.ToolOutputAvailable when tools.TryGetValue(chunk["toolCallId"]!.GetValue<string>(), out var tool):
                        tool["state"] = AiSdkUiStreamProtocol.StateOutputAvailable;
                        tool["output"] = chunk["output"]?.DeepClone();
                        break;
                    case AiSdkUiStreamProtocol.ToolOutputError when tools.TryGetValue(chunk["toolCallId"]!.GetValue<string>(), out var tool):
                        tool["state"] = AiSdkUiStreamProtocol.StateOutputError;
                        tool["errorText"] = chunk["errorText"]?.DeepClone();
                        break;
                    default:
                        if (type.StartsWith("data-", StringComparison.Ordinal)) {
                            var key = type + ":" + (chunk["id"]?.GetValue<string>() ?? parts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
                            var part = new JsonObject { ["type"] = type, ["id"] = chunk["id"]?.DeepClone(), ["data"] = chunk["data"]?.DeepClone() };
                            if (data.TryGetValue(key, out var existing)) {
                                parts[parts.IndexOf(existing)] = part;
                            } else {
                                parts.Add(part);
                            }
                            data[key] = part;
                        }
                        break;
                }
            }
        }
        return parts.Select(part => JsonSerializer.SerializeToElement(part)).ToArray();
    }

    private IEnumerable<JsonObject> OpenStep() {
        if (_stepOpen) yield break;
        _stepOpen = true;
        yield return new JsonObject { ["type"] = AiSdkUiStreamProtocol.StartStep };
    }

    private IEnumerable<JsonObject> CloseText() {
        if (_openText is null) yield break;
        var id = _openText;
        _openText = null;
        yield return new JsonObject { ["type"] = AiSdkUiStreamProtocol.TextEnd, ["id"] = id };
    }

    private JsonObject RunChunk() => new() {
        ["type"] = AiSdkUiStreamProtocol.RunPart, ["id"] = "run",
        ["data"] = JsonSerializer.SerializeToNode(_run, AssistantJson.Options)
    };
}
