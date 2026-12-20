import { describe, expect, it } from "vitest";
import type { AssistantModelInfo } from "$lib/api/generated/model";
import { ASSISTANT_MODEL_CAPABILITY, ASSISTANT_PROVIDER_KIND } from "$lib/api/generated/codes";
import { describeModel, groupByLab, isCompatible, modelLab } from "./assistant-models";
import { billingOf, openRouterCallback } from "./assistant-providers";

const model = (overrides: Partial<AssistantModelInfo>): AssistantModelInfo => ({
  id: "vendor/model", name: "Model", description: null, contextLength: null, capabilities: [], capabilitiesKnown: true,
  reasoningEfforts: [], promptPricePerMillion: null, completionPricePerMillion: null, ...overrides,
});

describe("assistant model picker", () => {
  it("offers only models that have every required capability, trusting unknown ones", () => {
    const vision = [ASSISTANT_MODEL_CAPABILITY.imageInput];
    expect(isCompatible(model({ capabilities: [ASSISTANT_MODEL_CAPABILITY.tools] }), vision)).toBe(false);
    expect(isCompatible(model({ capabilities: [ASSISTANT_MODEL_CAPABILITY.imageInput] }), vision)).toBe(true);
    expect(isCompatible(model({ capabilitiesKnown: false }), vision)).toBe(true);
  });

  it("summarizes capabilities, context and price", () => {
    expect(describeModel(model({
      capabilities: [ASSISTANT_MODEL_CAPABILITY.imageInput, ASSISTANT_MODEL_CAPABILITY.tools],
      contextLength: 400000, promptPricePerMillion: 1.25, completionPricePerMillion: "10",
    }))).toBe("Tools · Images — 400K context — $1.25 / $10.00 per 1M");
    expect(describeModel(model({ promptPricePerMillion: 0, completionPricePerMillion: 0 }))).toBe("Free");
  });
});

describe("OpenRouter return address", () => {
  const at = (url: string) => {
    const parsed = new URL(url);
    return { protocol: parsed.protocol, hostname: parsed.hostname, origin: parsed.origin, pathname: parsed.pathname };
  };

  it("returns to https and localhost pages but pastes the code on plain-HTTP LAN addresses", () => {
    expect(openRouterCallback(at("https://media.example/settings/assistant"))).toBe("https://media.example/settings/assistant");
    expect(openRouterCallback(at("http://localhost:8008/settings/assistant"))).toBe("http://localhost:8008/settings/assistant");
    expect(openRouterCallback(at("http://192.168.1.20:8008/settings/assistant"))).toBeNull();
  });
});

describe("model labs", () => {
  const option = (model: string, name: string, providerName = "OpenRouter") => ({ model, name, providerName });

  it("reads the lab from the routed id and display name", () => {
    expect(modelLab(option("openai/gpt-5-mini", "OpenAI: GPT-5 Mini"))).toEqual({ key: "openai", label: "OpenAI", monogram: "OA" });
    expect(modelLab(option("meta-llama/llama-4", "Llama 4"))).toMatchObject({ key: "meta-llama", label: "Meta Llama", monogram: "ML" });
    expect(modelLab(option("llama3.1:8b", "llama3.1:8b", "Ollama"))).toMatchObject({ key: "ollama", label: "Ollama" });
  });

  it("groups models by lab in alphabetical order", () => {
    const groups = groupByLab([
      option("qwen/qwen3", "Qwen: Qwen3"),
      option("anthropic/claude-sonnet", "Anthropic: Claude Sonnet"),
      option("openai/gpt-5", "OpenAI: GPT-5"),
      option("anthropic/claude-haiku", "Anthropic: Claude Haiku"),
    ]);
    expect(groups.map((group) => group.lab.label)).toEqual(["Anthropic", "OpenAI", "Qwen"]);
    expect(groups[0].models.map((model) => model.model)).toEqual(["anthropic/claude-sonnet", "anthropic/claude-haiku"]);
  });
});

describe("connection billing", () => {
  it("treats only ChatGPT accounts as plan usage, whatever the endpoint", () => {
    expect(billingOf({ kind: ASSISTANT_PROVIDER_KIND.chatGpt })).toBe("plan");
    expect(billingOf({ kind: ASSISTANT_PROVIDER_KIND.openRouter })).toBe("api");
    expect(billingOf({ kind: ASSISTANT_PROVIDER_KIND.openAiCompatible })).toBe("api");
    expect(billingOf({ kind: ASSISTANT_PROVIDER_KIND.anthropic })).toBe("api");
  });
});
