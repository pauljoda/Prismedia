import { describe, expect, it } from "vitest";
import type { AssistantModelInfo } from "$lib/api/generated/model";
import { ASSISTANT_MODEL_CAPABILITY } from "$lib/api/generated/codes";
import { describeModel, isCompatible } from "./assistant-models";
import { openRouterCallback } from "./assistant-providers";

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
