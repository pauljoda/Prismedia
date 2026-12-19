namespace Prismedia.Domain.Entities;

/// <summary>Author of a stored conversation message. The codes match the AI SDK message roles.</summary>
public enum AssistantMessageRole {
    /// <summary>The person.</summary>
    [Code("user")]
    User,

    /// <summary>The assistant.</summary>
    [Code("assistant")]
    Assistant
}
