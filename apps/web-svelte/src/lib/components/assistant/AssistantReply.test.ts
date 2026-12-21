import { render, screen } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { ASSISTANT_RUN_STATUS, ASSISTANT_TOOL_KIND, ENTITY_KIND } from "$lib/api/generated/codes";
import type { AssistantMessage, AssistantPart } from "$lib/assistant/assistant-messages";
import AssistantReply from "./AssistantReply.svelte";

vi.mock("$lib/assistant/assistant-session.svelte", () => ({
  useAssistantSession: () => ({ artwork: { get: () => null } }),
}));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({}) }));

const show = { id: "ad000000-1111-2222-3333-444444444444", kind: ENTITY_KIND.videoSeries, title: "Night Watch", childCount: 8 };
const other = { ...show, id: "ad000000-1111-2222-3333-555555555555", title: "Unrelated series" };
function step(tool: string, output: unknown, input: unknown = {}): AssistantPart {
  return { type: `tool-${tool}`, toolCallId: tool, state: "output-available", input, output };
}

it("keeps exploratory results out of chat during streaming and shows only the linked title once", async () => {
  const parts = [
    step(ASSISTANT_TOOL_KIND.findTitles, [show, other]),
    step(ASSISTANT_TOOL_KIND.getEntity, show),
    step(ASSISTANT_TOOL_KIND.listChildren, [{ ...other, kind: ENTITY_KIND.videoSeason, title: "Season 1" }]),
    step(ASSISTANT_TOOL_KIND.readApp, { summary: "List videos" }, { query: { limit: 5 } }),
  ];
  const message: AssistantMessage = { id: "reply", role: "assistant", parts };
  const { rerender } = render(AssistantReply, { message, streaming: true, decide: vi.fn() });
  expect(screen.queryAllByRole("link")).toHaveLength(0);
  expect(screen.getAllByText("List videos")[0]).toBeVisible();
  expect(screen.queryByText(/object Object/)).toBeNull();
  const text = `Subtitles for [Night Watch](entity:${show.id}). Example: \`[text](entity:${other.id})\``;
  await rerender({ message: { ...message, parts: [...parts, { type: "text", text }] }, streaming: false });
  expect(screen.queryByText(other.title)).toBeNull();
  expect(screen.queryByText("Season 1")).toBeNull();
  expect(screen.getAllByRole("link")).toHaveLength(2);
  expect(screen.getAllByText(show.title)).toHaveLength(2);
});

it("preserves direct dialogue results when no model is configured", () => {
  const message: AssistantMessage = { id: "direct", role: "assistant", parts: [
    step(ASSISTANT_TOOL_KIND.searchMoments, { candidates: [{ ...show, entityId: show.id, evidence: [] }] }),
    { type: "data-run", data: { runId: "direct", status: ASSISTANT_RUN_STATUS.completed, modelCalls: 0 } },
  ] };
  render(AssistantReply, { message, streaming: false, decide: vi.fn() });
  expect(screen.getByText(show.title)).toBeVisible();
});
