namespace Prismedia.Domain.Entities;

/// <summary>
/// Confidence label for a candidate answer, derived from the kinds of evidence behind it rather
/// than from a model's own estimate.
/// </summary>
public enum AssistantEvidenceConfidence {
    /// <summary>Independent direct evidence, such as dialogue and a matching overview.</summary>
    [Code("strong")]
    Strong,

    /// <summary>One direct source of evidence.</summary>
    [Code("likely")]
    Likely,

    /// <summary>Only indirect or partial evidence.</summary>
    [Code("possible")]
    Possible
}
