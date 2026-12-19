namespace Prismedia.Domain.Entities;

/// <summary>
/// Wire family of a configured assistant model provider. Local and cloud providers are equal
/// choices; the family only decides which adapter speaks to the endpoint.
/// </summary>
public enum AssistantProviderKind {
    /// <summary>
    /// Any endpoint that speaks the OpenAI chat-completions protocol: OpenAI, OpenRouter, and local
    /// servers such as Ollama, llama.cpp, vLLM or LM Studio.
    /// </summary>
    [Code("openai-compatible")]
    OpenAiCompatible,

    /// <summary>The Anthropic Messages API.</summary>
    [Code("anthropic")]
    Anthropic
}
