import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { ASSISTANT_USAGE_PERIOD as Period } from "$lib/api/generated/codes";
import AssistantUsage from "./AssistantUsage.svelte";

const usage = vi.hoisted(() => vi.fn());
vi.mock("$lib/api/generated/prismedia", () => ({ getAssistantUsage: usage, saveAssistantLimits: vi.fn() }));

it("separates the plan comparison from API spending and refreshes details for the selected period", async () => {
  const week = { calls: 2, planCalls: 2, automationCalls: 1, planAutomationCalls: 1,
    inputTokens: 1900, outputTokens: 100, unpricedCalls: 0, estimatedUsd: 0 };
  const today = { ...week, calls: 0, planCalls: 0, automationCalls: 0, inputTokens: 0, outputTokens: 0 };
  usage.mockResolvedValue({ status: 200, data: { today, week, month: week, limits: {}, groups: [], chats: [],
    automation: [], plan: { tokens: 2000, comparedTokens: 2000, equivalentUsd: 0.01 } } });
  render(AssistantUsage, { props: { showNsfw: false } });
  expect(await screen.findByText(/ChatGPT plan · 2 calls/)).toBeVisible();
  expect(screen.getByText(/About \$0.01/)).toBeVisible();
  expect(screen.getByText("Estimated API cost").parentElement).toHaveTextContent("–");
  expect(usage).toHaveBeenCalledWith({ period: Period.week, showNsfw: false });
  await fireEvent.click(screen.getByText("Today"));
  await waitFor(() => expect(usage).toHaveBeenCalledWith({ period: Period.today, showNsfw: false }));
  expect(screen.queryByText(/About \$0.01/)).toBeNull();
});
