using Microsoft.EntityFrameworkCore;
using Prismedia.Contracts.Assistant;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Published standard, uncached API rates. Never used for ChatGPT billing or budget admission.
/// https://developers.openai.com/api/docs/pricing (December 2026). Match only exact model IDs.</summary>
internal static class OpenAiReferenceRates {
    internal const string Luna = "gpt-6-luna";
    internal const decimal LunaInput = 0.10m;
    internal const decimal LunaOutput = 0.50m;
    private const int LongContext = 272_000;
    private static readonly Dictionary<string, (decimal Input, decimal Output)> Rates = new(StringComparer.Ordinal) {
        [Luna] = (LunaInput, LunaOutput),
        ["gpt-6.1-terra"] = (1, 5),
        ["gpt-6.2-sol"] = (2, 10),
        ["gpt-6.3-astra"] = (8, 40)
    };

    internal static async Task<AssistantPlanComparison> CompareAsync(IQueryable<AssistantCallRow> calls, CancellationToken token) {
        // The long-context threshold applies to a single request, never to a whole thread.
        var groups = await calls.Where(c => c.Plan).GroupBy(c => new { c.Model, Long = c.InputTokens > LongContext })
            .Select(g => new { g.Key.Model, g.Key.Long, Input = g.Sum(c => c.InputTokens), Output = g.Sum(c => c.OutputTokens) })
            .ToListAsync(token);
        long reported = 0, matched = 0;
        decimal estimate = 0;
        foreach (var group in groups) {
            reported += group.Input + group.Output;
            if (!Rates.TryGetValue(group.Model, out var rate)) continue;
            matched += group.Input + group.Output;
            estimate += (rate.Input * group.Input * (group.Long ? 2 : 1)
                + rate.Output * group.Output * (group.Long ? 1.5m : 1)) / 1_000_000m;
        }
        return new(reported, matched, estimate);
    }
}
