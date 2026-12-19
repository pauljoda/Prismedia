using System.Text.RegularExpressions;

namespace Prismedia.Application.Assistant;

/// <summary>Validates citations in an answer against the run's evidence ledger.</summary>
public static partial class AssistantCitations {
    /// <summary>
    /// Returns the answer with unknown citations replaced by <c>[unverified]</c>, and how many were
    /// replaced. A model cannot make an answer look supported by referencing evidence that does not exist.
    /// </summary>
    public static (string Text, int Fabricated) Validate(string text, Func<string, bool> isRecorded) {
        var fabricated = 0;
        var result = Reference().Replace(text, match => {
            var references = match.Groups["refs"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var kept = references.Where(isRecorded).ToArray();
            fabricated += references.Length - kept.Length;
            return kept.Length == references.Length ? match.Value
                : kept.Length == 0 ? "[unverified]"
                : $"[{string.Join(", ", kept)}]";
        });
        return (result, fabricated);
    }

    [GeneratedRegex(@"\[(?<refs>e\d+(?:\s*,\s*e\d+)*)\]")]
    private static partial Regex Reference();
}
