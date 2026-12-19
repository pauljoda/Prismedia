import type { AssistantModelInfo } from "$lib/api/generated/model";
import { ASSISTANT_MODEL_CAPABILITY, ASSISTANT_MODEL_ROLE } from "$lib/api/generated/codes";

/** Short labels for capability codes, in display order. */
export const CAPABILITY_LABELS: ReadonlyArray<readonly [string, string]> = [
  [ASSISTANT_MODEL_CAPABILITY.tools, "Tools"],
  [ASSISTANT_MODEL_CAPABILITY.imageInput, "Images"],
  [ASSISTANT_MODEL_CAPABILITY.audioInput, "Audio"],
  [ASSISTANT_MODEL_CAPABILITY.videoInput, "Video"],
  [ASSISTANT_MODEL_CAPABILITY.reasoning, "Reasoning"],
];

/** Display name of each kind of work. */
export const ROLE_LABELS: Record<string, string> = {
  [ASSISTANT_MODEL_ROLE.chat]: "Chat",
  [ASSISTANT_MODEL_ROLE.utility]: "Quick tasks",
  [ASSISTANT_MODEL_ROLE.vision]: "Vision",
};

/** Whether a model can do work that needs every one of `required`. Unknown capabilities are trusted. */
export function isCompatible(model: AssistantModelInfo, required: readonly string[]): boolean {
  return !model.capabilitiesKnown || required.every((capability) => model.capabilities.includes(capability));
}

/** One-line summary: capabilities, context and price per million tokens. */
export function describeModel(model: AssistantModelInfo): string {
  const parts: string[] = [];
  if (model.capabilitiesKnown) {
    const labels = CAPABILITY_LABELS.filter(([code]) => model.capabilities.includes(code)).map(([, label]) => label);
    if (labels.length) parts.push(labels.join(" · "));
  }
  const context = model.contextLength == null ? null : Number(model.contextLength);
  if (context) parts.push(`${formatTokens(context)} context`);
  const prompt = model.promptPricePerMillion == null ? null : Number(model.promptPricePerMillion);
  const completion = model.completionPricePerMillion == null ? null : Number(model.completionPricePerMillion);
  if (prompt === 0 && completion === 0) parts.push("Free");
  else if (prompt != null && completion != null) parts.push(`${formatUsd(prompt)} / ${formatUsd(completion)} per 1M`);
  return parts.join(" — ");
}

/** Token counts as 8K, 128K, 1M. */
export function formatTokens(tokens: number): string {
  if (tokens >= 1_000_000) return `${trim(tokens / 1_000_000)}M`;
  if (tokens >= 1000) return `${trim(tokens / 1000)}K`;
  return String(tokens);
}

/** US dollars with cents, or more precision under a cent. */
export function formatUsd(value: number): string {
  return `$${value >= 0.01 || value === 0 ? value.toFixed(2) : trim(value, 4)}`;
}

function trim(value: number, digits = 1): string {
  return Number(value.toFixed(digits)).toString();
}
