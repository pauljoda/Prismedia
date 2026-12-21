namespace Prismedia.Domain.Entities;

/// <summary>Durable sources the assistant can consult when explaining its work.</summary>
public enum AssistantActivitySource {
    /// <summary>The caller's own chat decisions.</summary>
    [Code("chat")] Chat,
    /// <summary>Metadata checks and saved edits.</summary>
    [Code("metadata")] Metadata,
    /// <summary>Individual episode replacements.</summary>
    [Code("upgrades")] Upgrades,
    /// <summary>Series plan activity and assessments.</summary>
    [Code("monitoring")] Monitoring,
    /// <summary>Assisted searches on active monitors.</summary>
    [Code("searches")] Searches,
    /// <summary>Current local findings and audiobook cleanup.</summary>
    [Code("findings")] Findings
}
