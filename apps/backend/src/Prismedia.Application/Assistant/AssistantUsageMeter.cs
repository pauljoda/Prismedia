using System.Diagnostics;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>Accumulates reported tokens independently of whether a turn completes. Rates are captured per execution.</summary>
internal sealed class AssistantUsageMeter(AssistantUsageEvent? previous, Stopwatch active) {
    private int reportedCalls;
    private decimal? inputRate;
    private decimal? outputRate;
    private int newCalls;
    private long input;
    private long output;
    private int tools;
    private bool reported;

    public AssistantRunUsage Usage => new((previous?.ModelCalls ?? 0) + newCalls, (previous?.ToolCalls ?? 0) + tools,
        (previous?.InputTokens ?? 0) + input, (previous?.OutputTokens ?? 0) + output,
        TimeSpan.FromMilliseconds(previous?.ElapsedMs ?? 0) + active.Elapsed);

    public void Price(AssistantModelInfo? info) {
        inputRate = info?.PromptPricePerMillion;
        outputRate = info?.CompletionPricePerMillion;
    }

    public void StartCall() { newCalls++; reported = false; }
    public void StartTool() => tools++;
    public void Record(AssistantUsageUpdate update) {
        if (!reported && (update.InputTokens > 0 || update.OutputTokens > 0)) reportedCalls++;
        reported |= update.InputTokens > 0 || update.OutputTokens > 0;
        input += update.InputTokens;
        output += update.OutputTokens;
    }

    public AssistantUsageEvent Snapshot(AssistantModelProfile? profile, IReadOnlySet<AssistantEgressCategory> egress) {
        var usage = Usage;
        var plan = profile?.Kind == AssistantProviderKind.ChatGpt || previous?.UsesChatGptPlan == true;
        var cost = (inputRate * input + outputRate * output) / 1_000_000m;
        var known = cost is null && previous?.EstimatedUsd is null ? null : (decimal?)((previous?.EstimatedUsd ?? 0) + (cost ?? 0));
        return new AssistantUsageEvent(usage.ModelCalls, usage.ToolCalls, usage.InputTokens, usage.OutputTokens,
            profile?.ProviderName ?? previous?.Provider, profile?.Model ?? previous?.Model,
            egress.Select(category => category.ToCode()).Concat(previous?.EgressSent ?? []).Distinct().Order(StringComparer.Ordinal).ToArray(),
            known, previous?.Incomplete == true || reportedCalls < newCalls || (newCalls > 0 && cost is null && !plan),
            (long)usage.Elapsed.TotalMilliseconds, profile?.ProviderId ?? previous?.ProviderId, plan);
    }
}
