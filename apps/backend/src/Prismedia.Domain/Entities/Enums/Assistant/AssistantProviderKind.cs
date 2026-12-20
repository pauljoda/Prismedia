namespace Prismedia.Domain.Entities;

/// <summary>
/// Wire family of a configured assistant model provider. Local and cloud providers are equal
/// choices; the family only decides which adapter speaks to the endpoint.
/// </summary>
public enum AssistantProviderKind {
    /// <summary>
    /// Any endpoint that speaks the OpenAI chat-completions protocol: OpenAI and local servers such
    /// as Ollama, llama.cpp, vLLM or LM Studio.
    /// </summary>
    [Code("openai-compatible")]
    OpenAiCompatible,

    /// <summary>The Anthropic Messages API.</summary>
    [Code("anthropic")]
    Anthropic,

    /// <summary>
    /// OpenRouter: one account reaching many model vendors, with a model catalog that states each
    /// model's capabilities and prices. Connected by signing in, so no key is pasted.
    /// </summary>
    [Code("openrouter")]
    OpenRouter,

    /// <summary>Personal ChatGPT plan using the public Responses API.</summary>
    [Code("chatgpt")]
    ChatGpt
}
