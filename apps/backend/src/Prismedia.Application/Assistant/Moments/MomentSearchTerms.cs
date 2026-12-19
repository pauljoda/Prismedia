namespace Prismedia.Application.Assistant.Moments;

/// <summary>Turns free text or model-supplied terms into a bounded, normalized term list.</summary>
public static class MomentSearchTerms {
    /// <summary>Most terms one search may use.</summary>
    public const int MaxTerms = 10;
    private const int MaxTermLength = 60;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal) {
        "a", "an", "and", "are", "as", "at", "be", "but", "by", "can", "could", "did", "do", "does", "episode",
        "episodes", "find", "for", "from", "get", "had", "has", "have", "he", "her", "him", "his", "how", "i",
        "in", "into", "is", "it", "its", "me", "movie", "my", "of", "on", "one", "or", "scene", "she", "show",
        "so", "that", "the", "their", "them", "then", "there", "they", "this", "to", "was", "we", "were",
        "what", "when", "where", "which", "who", "why", "will", "with", "would", "you", "your"
    };

    /// <summary>Extracts content words from a person's question, dropping filler such as "find me the episode where".</summary>
    public static IReadOnlyList<string> FromQuestion(string text) =>
        Normalize(Split(text).Where(word => !StopWords.Contains(word)));

    /// <summary>Normalizes explicit terms or phrases, removing duplicates and control characters.</summary>
    public static IReadOnlyList<string> Normalize(IEnumerable<string> terms) {
        var result = new List<string>();
        foreach (var raw in terms) {
            var term = string.Join(' ', Split(raw));
            if (term.Length is < 2 or > MaxTermLength || result.Contains(term)) continue;
            result.Add(term);
            if (result.Count == MaxTerms) break;
        }
        return result;
    }

    /// <summary>Most terms a search runs once phrase words are added.</summary>
    public const int MaxExpandedTerms = 14;

    /// <summary>
    /// Adds the content words of each multi-word term after the terms themselves. Phrases only match
    /// exact wording, so "rival trainer" alone would miss "my rival trained hard"; the words still find
    /// it, while a real phrase hit scores higher because it matches the phrase and its words.
    /// </summary>
    /// <param name="terms">Normalized terms, most important first.</param>
    public static IReadOnlyList<string> WithPhraseWords(IReadOnlyList<string> terms) {
        var result = terms.ToList();
        foreach (var word in terms.Where(term => term.Contains(' ')).SelectMany(term => term.Split(' '))) {
            if (result.Count >= MaxExpandedTerms) break;
            if (word.Length >= 3 && !StopWords.Contains(word) && !result.Contains(word)) result.Add(word);
        }
        return result;
    }

    /// <summary>Lower-cased words of <paramref name="text"/>, punctuation removed.</summary>
    public static IReadOnlyList<string> Words(string text) => Split(text).ToArray();

    private static IEnumerable<string> Split(string text) =>
        new string(text.Select(ch => char.IsLetterOrDigit(ch) || ch == '\'' ? char.ToLowerInvariant(ch) : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.Trim('\''))
            .Where(word => word.Length > 0);
}
