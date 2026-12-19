using System.Text.Json;
using Prismedia.Api.Endpoints.Assistant;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Api.Tests.Assistant;

/// <summary>
/// Guards the AI SDK UI message stream projection: the live chunk sequence is well formed, and
/// history parts fold from the same events so a reloaded conversation matches what streamed.
/// </summary>
public sealed class AiSdkUiMessageProjectorTests {
    private static readonly Guid RunId = Guid.Parse("00000000-0000-0000-0000-0000000000f1");

    [Fact]
    public void LiveStreamOpensStepsAndClosesWithFinish() {
        var projector = new AiSdkUiMessageProjector(RunId);
        var types = Events().SelectMany(projector.Chunks).Concat(projector.Close())
            .Select(chunk => chunk["type"]!.GetValue<string>()).ToList();

        Assert.True(projector.Finished);
        Assert.Equal(AssistantRunStatus.Completed, projector.FinalStatus);
        Assert.Equal(AiSdkUiStreamProtocol.StartStep, types.First(type => !type.StartsWith("data-", StringComparison.Ordinal)));
        Assert.Equal(AiSdkUiStreamProtocol.Finish, types[^1]);
        Assert.Equal(types.Count(type => type == AiSdkUiStreamProtocol.TextStart), types.Count(type => type == AiSdkUiStreamProtocol.TextEnd));
        Assert.Contains(AiSdkUiStreamProtocol.ToolOutputAvailable, types);
        Assert.Contains(AiSdkUiStreamProtocol.EvidencePart, types);
    }

    [Fact]
    public void HistoryFoldsTextToolAndEvidenceParts() {
        var parts = AiSdkUiMessageProjector.Parts(RunId, Events());
        var types = parts.Select(part => part.GetProperty("type").GetString()).ToList();

        var tool = parts.Single(part => part.GetProperty("type").GetString() == AiSdkUiStreamProtocol.ToolPartPrefix + "search_moments");
        Assert.Equal(AiSdkUiStreamProtocol.StateOutputAvailable, tool.GetProperty("state").GetString());
        var texts = parts.Where(part => part.GetProperty("type").GetString() == AiSdkUiStreamProtocol.TextPart).ToList();
        Assert.Equal("Episode 12 is the one [e1].", Assert.Single(texts).GetProperty("text").GetString());
        Assert.Single(types, type => type == AiSdkUiStreamProtocol.EvidencePart);
        Assert.Single(types, type => type == AiSdkUiStreamProtocol.RunPart);
    }

    [Fact]
    public void FailedRunsEndWithAnErrorBeforeFinish() {
        var projector = new AiSdkUiMessageProjector(RunId);
        _ = projector.Chunks(Event(1, AssistantEventKind.Status, new AssistantStatusEvent(AssistantRunStatus.Failed.ToCode(), "No model is configured."))).ToList();
        var close = projector.Close().ToList();

        Assert.Equal(AiSdkUiStreamProtocol.Error, close[^2]["type"]!.GetValue<string>());
        Assert.Equal(AiSdkUiStreamProtocol.FinishError, close[^1]["finishReason"]!.GetValue<string>());
    }

    private static List<AssistantRunEvent> Events() {
        var input = JsonSerializer.SerializeToElement(new { question = "pikachu sick" });
        var output = JsonSerializer.SerializeToElement(new { candidates = 1 });
        return [
            Event(1, AssistantEventKind.Status, new AssistantStatusEvent(AssistantRunStatus.Running.ToCode(), null)),
            Event(2, AssistantEventKind.ToolCall, new AssistantToolCallEvent("call-1", "search_moments", input)),
            Event(3, AssistantEventKind.Evidence, new AssistantEvidenceEvent(new AssistantEvidenceView(
                "e1", AssistantEvidenceKind.SubtitleCue.ToCode(), Guid.NewGuid(), "He has a fever.", 612, 615, "en", "English", null))),
            Event(4, AssistantEventKind.ToolResult, new AssistantToolResultEvent("call-1", "search_moments", output, null)),
            Event(5, AssistantEventKind.Text, new AssistantTextEvent("t1", "Episode 12 ")),
            Event(6, AssistantEventKind.Text, new AssistantTextEvent("t1", "is the one [e1].")),
            Event(7, AssistantEventKind.Status, new AssistantStatusEvent(AssistantRunStatus.Completed.ToCode(), null))
        ];
    }

    private static AssistantRunEvent Event<T>(long sequence, AssistantEventKind kind, T payload) =>
        new(RunId, sequence, kind, JsonSerializer.SerializeToElement(payload, AssistantJson.Options), DateTimeOffset.UnixEpoch);
}
