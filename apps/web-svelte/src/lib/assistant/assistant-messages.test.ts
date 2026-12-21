import { describe, expect, it } from "vitest";
import { ASSISTANT_RUN_STATUS } from "$lib/api/generated/codes";
import { chatSpend, entityFacts, episodeTitle, type AssistantMessage, type AssistantRunData } from "./assistant-messages";

describe("episodeTitle", () => {
  it("drops a repeated series name and episode code", () => {
    expect(episodeTitle("Pocket Critters - S01E02 - Beach Day", "Pocket Critters", "S01E02")).toBe("Beach Day");
  });

  it("keeps a clean title and never returns an empty one", () => {
    expect(episodeTitle("Beach Day", "Pocket Critters", "S01E02")).toBe("Beach Day");
    expect(episodeTitle("Pocket Critters", "Pocket Critters", "")).toBe("Pocket Critters");
  });
});

describe("entityFacts", () => {
  it("reads one Entity, a title list, and nothing from unfinished steps", () => {
    const facts = { id: "a", kind: "movie", title: "Glass Harbor", owned: true, isWanted: false, childCount: 0 };
    expect(entityFacts({ id: "1", tool: "get_entity", state: "done", input: null, output: facts })).toEqual([facts]);
    expect(entityFacts({ id: "2", tool: "find_titles", state: "done", input: null, output: [facts, facts] })).toHaveLength(2);
    expect(entityFacts({ id: "3", tool: "find_titles", state: "running", input: null, output: null })).toEqual([]);
  });
});

it("sums one snapshot per reply with prior attempts, distinguishing missing prices from free usage", () => {
  const reply = (id: string, data: Partial<AssistantRunData>): AssistantMessage => ({
    id, role: "assistant", parts: [{ type: "data-run", data: {
      runId: id, status: ASSISTANT_RUN_STATUS.completed, modelCalls: 1, inputTokens: 10, outputTokens: 5, ...data,
    } }],
  });
  const priced = [reply("a", { estimatedUsd: 0.125, previous: { inputTokens: 22, outputTokens: 7, knownUsd: 0.25, incomplete: false } }),
    reply("b", { estimatedUsd: 0 })];
  const plan = reply("personal", { usesChatGptPlan: true });
  expect(chatSpend([plan])).toEqual({ modelCalls: 1, planTokens: 15, inputTokens: 10, outputTokens: 5, knownUsd: 0, incomplete: false, usesChatGptPlan: true });
  expect(chatSpend([...priced, plan])).toMatchObject({ inputTokens: 52, knownUsd: 0.375, usesChatGptPlan: true, incomplete: false });
  const retried = reply("retry", { estimatedUsd: 0.1, previous: {
    inputTokens: 10, outputTokens: 5, planTokens: 15, usesChatGptPlan: true, knownUsd: 0, incomplete: false, modelCalls: 2,
  } });
  expect(chatSpend([retried, plan])).toMatchObject({ modelCalls: 4, planTokens: 30, knownUsd: 0.1, inputTokens: 30 });
  expect(chatSpend(priced)).toEqual({ modelCalls: null, planTokens: 0, inputTokens: 42, outputTokens: 17, knownUsd: 0.375, incomplete: false });
  expect(chatSpend([...priced, reply("c", {})])).toEqual({ modelCalls: null, planTokens: 0, inputTokens: 52, outputTokens: 22, knownUsd: 0.375, incomplete: true });
});
