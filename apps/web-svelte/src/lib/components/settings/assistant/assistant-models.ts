import type { AssistantModelInfo } from "$lib/api/generated/model";
import { ASSISTANT_MODEL_CAPABILITY, ASSISTANT_MODEL_ROLE, ASSISTANT_REASONING_EFFORT } from "$lib/api/generated/codes";

export const EFFORT_LABELS: Record<string, string> = {
  [ASSISTANT_REASONING_EFFORT.none]: "None",
  [ASSISTANT_REASONING_EFFORT.low]: "Low",
  [ASSISTANT_REASONING_EFFORT.medium]: "Medium",
  [ASSISTANT_REASONING_EFFORT.high]: "High",
  [ASSISTANT_REASONING_EFFORT.extraHigh]: "Extra high",
};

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
  [ASSISTANT_MODEL_ROLE.background]: "Background",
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
  if (value > 0 && value < 0.0001) return "<$0.0001";
  return new Intl.NumberFormat("en-US", { style: "currency", currency: "USD", maximumFractionDigits: 4 }).format(value);
}

function trim(value: number, digits = 1): string {
  return Number(value.toFixed(digits)).toString();
}

/** The lab that made a model, used to group the model picker. */
export interface ModelLab {
  /** Stable grouping key, lower case. */
  key: string;
  /** Display name, such as "OpenAI". */
  label: string;
  /** Up to two letters for the lab's tile. */
  monogram: string;
}

/**
 * Reads the lab from a routed model id ("anthropic/claude-…") and its display name
 * ("Anthropic: Claude …"). A local model with neither, such as "llama3.1:8b", is grouped under
 * the provider that serves it.
 */
export function modelLab(model: { model: string; name: string; providerName: string; usesChatGptPlan?: boolean | null }): ModelLab {
  if (model.usesChatGptPlan) return { key: "openai", label: "OpenAI", monogram: "OA" };
  const slash = model.model.indexOf("/");
  const colon = model.name.indexOf(": ");
  const named = colon > 0 ? model.name.slice(0, colon).trim() : null;
  const routed = slash > 0 ? model.model.slice(0, slash).replace(/^~/, "") : null;
  const label = named ?? (routed ? titleCase(routed) : model.providerName);
  const key = (routed ?? label).toLowerCase();
  return { key, label, monogram: monogram(label) };
}

/** Groups models by lab, labs in alphabetical order, models in their given order. */
export function groupByLab<T extends { model: string; name: string; providerName: string }>(
  models: readonly T[],
): { lab: ModelLab; models: T[] }[] {
  const groups = new Map<string, { lab: ModelLab; models: T[] }>();
  for (const model of models) {
    const lab = modelLab(model);
    const group = groups.get(lab.key) ?? { lab, models: [] };
    group.models.push(model);
    groups.set(lab.key, group);
  }
  return [...groups.values()].sort((a, b) => a.lab.label.localeCompare(b.lab.label));
}

function titleCase(slug: string): string {
  return slug.split(/[-_]/).filter(Boolean).map((word) => word[0].toUpperCase() + word.slice(1)).join(" ");
}

function monogram(label: string): string {
  const words = label.split(/[\s.-]+/).filter((word) => /[a-z0-9]/i.test(word));
  if (words.length >= 2) return (words[0][0] + words[1][0]).toUpperCase();
  const word = words[0] ?? "?";
  const capitals = word.match(/[A-Z]/g);
  if (capitals && capitals.length >= 2) return capitals.slice(0, 2).join("");
  return word.slice(0, 2).replace(/^./, (c) => c.toUpperCase());
}

/** Identifies a chat model option. */
export function modelKey(option: { providerId: string; model: string }): string {
  return `${option.providerId}\u0000${option.model}`;
}
