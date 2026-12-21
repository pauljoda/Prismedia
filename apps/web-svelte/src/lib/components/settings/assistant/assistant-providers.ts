import { ASSISTANT_EGRESS_CATEGORY, ASSISTANT_PROVIDER_KIND } from "$lib/api/generated/codes";
import type { AssistantProviderView } from "$lib/api/generated/model";

/** Account controls for personal ChatGPT usage and credit limits. */
export const CHATGPT_USAGE = "https://chatgpt.com/settings/usage";

/** Provider families, none preferred. */
export const KIND_OPTIONS = [
  { value: ASSISTANT_PROVIDER_KIND.openRouter, label: "OpenRouter" },
  { value: ASSISTANT_PROVIDER_KIND.openAiCompatible, label: "OpenAI-compatible", annotation: "Ollama, llama.cpp, LM Studio, vLLM, OpenAI" },
  { value: ASSISTANT_PROVIDER_KIND.anthropic, label: "Anthropic" },
];

/** Data categories a provider may receive. */
export const EGRESS_OPTIONS = [
  { value: ASSISTANT_EGRESS_CATEGORY.metadata, label: "Titles and descriptions", detail: "Required to answer questions" },
  { value: ASSISTANT_EGRESS_CATEGORY.transcriptExcerpts, label: "Dialogue excerpts", detail: "Short subtitle lines found by search" },
  { value: ASSISTANT_EGRESS_CATEGORY.artwork, label: "Artwork thumbnails", detail: "Small plugin posters and covers for approved Vision checks" },
  { value: ASSISTANT_EGRESS_CATEGORY.attachments, label: "Chat attachments", detail: "Allow people to share resized screenshots and short text excerpts they attach in chat" },
  { value: ASSISTANT_EGRESS_CATEGORY.frames, label: "Video frames", detail: "Up to five stills from a local video for approved identification checks. May include faces and burned-in subtitles." },
  { value: ASSISTANT_EGRESS_CATEGORY.audio, label: "Audio clips", detail: "Not used yet" },
];

/** Display name of a provider family code. */
export function kindLabel(kind: string): string {
  return KIND_OPTIONS.find((option) => option.value === kind)?.label ?? kind;
}

/**
 * Where OpenRouter should send the person back, or null when it cannot: OpenRouter accepts https
 * and localhost, so a plain-HTTP LAN address uses the paste-the-code flow instead.
 */
export function openRouterCallback(location: Pick<Location, "protocol" | "hostname" | "origin" | "pathname">): string | null {
  const local = location.hostname === "localhost" || location.hostname === "127.0.0.1" || location.hostname === "[::1]";
  return location.protocol === "https:" || local ? `${location.origin}${location.pathname}` : null;
}

/**
 * How a connection's requests are paid for: a personal ChatGPT plan, or the provider's API billing
 * for every other connection. Nothing is inferred from the endpoint, since a private address can
 * still be a billed proxy.
 */
export type AssistantBilling = "plan" | "api";

/** Display names for each billing mode. */
export const BILLING_LABELS: Record<AssistantBilling, string> = {
  plan: "ChatGPT plan",
  api: "API key",
};

/** One-line billing detail shown under a mode choice. */
export const BILLING_DETAILS: Record<AssistantBilling, string> = {
  plan: "Uses your ChatGPT plan limits and credits",
  api: "Billed through the provider’s API",
};

/** Billing mode of a connection: ChatGPT accounts use the plan, every other connection its API. */
export function billingOf(provider: Pick<AssistantProviderView, "kind">): AssistantBilling {
  return provider.kind === ASSISTANT_PROVIDER_KIND.chatGpt ? "plan" : "api";
}
