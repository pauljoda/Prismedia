namespace Prismedia.Domain.Entities;

/// <summary>
/// A kind of work the assistant gives a model. Each has its own model choice, so chat can use a
/// capable model while quick tasks use a cheap one and frame analysis uses one that can see.
/// </summary>
public enum AssistantModelRole {
    /// <summary>Conversation: plans, calls tools and writes the cited answer.</summary>
    [Code("chat")]
    Chat,

    /// <summary>Short text tasks such as naming a conversation or expanding search terms.</summary>
    [Code("utility")]
    Utility,

    /// <summary>Looking at video frames and artwork.</summary>
    [Code("vision")]
    Vision,

    /// <summary>Optional background analysis of scheduled library checks. Never falls back to chat.</summary>
    [Code("background")]
    Background
}
