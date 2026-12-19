using Prismedia.Domain.Entities;

namespace Prismedia.Domain.Assistant;

/// <summary>What each kind of work needs from a model, and what it falls back to when unset.</summary>
public static class AssistantModelRoles {
    /// <summary>Capabilities a model must have to serve <paramref name="role"/>.</summary>
    public static IReadOnlyList<AssistantModelCapability> Requirements(AssistantModelRole role) => role switch {
        AssistantModelRole.Chat => [AssistantModelCapability.Tools],
        AssistantModelRole.Vision => [AssistantModelCapability.ImageInput],
        _ => []
    };

    /// <summary>
    /// The role whose model serves <paramref name="role"/> when it has none of its own. Quick tasks
    /// reuse the chat model; vision never falls back, because the chat model may not see.
    /// </summary>
    public static AssistantModelRole? FallbackFor(AssistantModelRole role) =>
        role == AssistantModelRole.Utility ? AssistantModelRole.Chat : null;

    /// <summary>
    /// Whether a model with <paramref name="capabilities"/> can serve <paramref name="role"/>.
    /// A model whose capabilities are unknown, such as one on a local server, is allowed.
    /// </summary>
    public static bool Allows(AssistantModelRole role, IReadOnlyCollection<AssistantModelCapability>? capabilities) =>
        capabilities is null || Requirements(role).All(capabilities.Contains);
}
