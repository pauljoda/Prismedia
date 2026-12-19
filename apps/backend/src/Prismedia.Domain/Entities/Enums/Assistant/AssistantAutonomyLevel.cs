namespace Prismedia.Domain.Entities;

/// <summary>How far the assistant may act without asking, for one managed series or token.</summary>
public enum AssistantAutonomyLevel {
    /// <summary>Findings and previews only. Nothing outside the run changes.</summary>
    [Code("investigate")]
    Investigate,

    /// <summary>May stage budgeted downloads privately. Every library change needs approval.</summary>
    [Code("prepare")]
    Prepare,

    /// <summary>
    /// May attach unambiguous additions and proven upgrades after every deterministic check passes.
    /// Merges, ownership moves, ambiguous mappings and deletions still need approval.
    /// </summary>
    [Code("maintain")]
    Maintain
}
