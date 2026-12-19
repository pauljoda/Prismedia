using Prismedia.Domain.Entities;

namespace Prismedia.Domain.Assistant;

/// <summary>
/// Derives a candidate's confidence label from the kinds of evidence behind it. A model's own
/// certainty never sets the label.
/// </summary>
public static class AssistantEvidenceConfidencePolicy {
    private static readonly HashSet<AssistantEvidenceKind> Direct = [
        AssistantEvidenceKind.SubtitleCue,
        AssistantEvidenceKind.Overview,
        AssistantEvidenceKind.Frame
    ];

    /// <summary>Returns the confidence for a candidate supported by <paramref name="evidenceKinds"/>.</summary>
    /// <param name="evidenceKinds">Kinds of evidence recorded for the candidate.</param>
    /// <param name="directHits">How many separate direct matches (cues, overview sentences, frames) support it.</param>
    public static AssistantEvidenceConfidence For(IReadOnlyCollection<AssistantEvidenceKind> evidenceKinds, int directHits) {
        var directKinds = evidenceKinds.Where(Direct.Contains).Distinct().Count();
        if (directKinds >= 2) return AssistantEvidenceConfidence.Strong;
        if (directKinds == 1 && directHits >= 3) return AssistantEvidenceConfidence.Strong;
        if (directKinds == 1) return AssistantEvidenceConfidence.Likely;
        return AssistantEvidenceConfidence.Possible;
    }
}
