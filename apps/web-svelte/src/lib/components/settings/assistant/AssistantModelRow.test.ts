import { fireEvent, render, screen } from "@testing-library/svelte";
import { beforeEach, expect, it, vi } from "vitest";
import { ASSISTANT_EGRESS_CATEGORY, ASSISTANT_MODEL_ROLE, ASSISTANT_PROVIDER_KIND } from "$lib/api/generated/codes";
import AssistantModelRow from "./AssistantModelRow.svelte";

vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ isAdmin: true, ai: { enabled: true } }) }));

const plan = { id: "plan", name: "ChatGPT", kind: ASSISTANT_PROVIDER_KIND.chatGpt, enabled: true, hasApiKey: true,
  endpoint: null, updatedAt: "", egressCategories: [ASSISTANT_EGRESS_CATEGORY.metadata], allowAutomation: false };
const api = { ...plan, id: "api", name: "Hosted", kind: ASSISTANT_PROVIDER_KIND.openRouter, allowAutomation: null };
const chat = { role: ASSISTANT_MODEL_ROLE.chat, providerId: "api", model: "vendor/large", reasoningEffort: null,
  maxOutputTokens: 4000, requiredCapabilities: [], fallbackRole: null };
const catalogs = { api: { providerId: "api", models: [], error: null }, plan: { providerId: "plan", models: [], error: null } };
const props = (onSave = vi.fn(async () => null)) =>
  ({ assignment: chat, providers: [plan, api], columns: [plan, api], catalogs, loadCatalog: vi.fn(), onSave });

beforeEach(() => localStorage.clear());

it("opens a model picker for only the picked connection when nothing is remembered there", async () => {
  const values = props();
  render(AssistantModelRow, { props: values });
  expect(screen.getByRole("button", { name: "Chat on Hosted, API key" })).toHaveAttribute("aria-pressed", "true");
  await fireEvent.click(screen.getByRole("button", { name: "Chat on ChatGPT, ChatGPT plan" }));
  expect(values.onSave).not.toHaveBeenCalled();
  expect(screen.queryByRole("radio")).toBeNull();
  expect(screen.getByText(/Chat moves here when you save/)).toBeVisible();
  expect(screen.getByRole("button", { name: "Use ChatGPT" })).toBeDisabled();
});

it("moves work back to a remembered model in one step without touching the other connection", async () => {
  localStorage.setItem(`prismedia.assistant.${ASSISTANT_MODEL_ROLE.chat}.choice.plan`, JSON.stringify({ model: "plan-model", effort: null, maxTokens: null }));
  const values = props();
  render(AssistantModelRow, { props: values });
  await fireEvent.click(screen.getByRole("button", { name: "Chat on ChatGPT, ChatGPT plan" }));
  expect(values.onSave).toHaveBeenCalledWith(ASSISTANT_MODEL_ROLE.chat, "plan", "plan-model", null, null);
  expect(JSON.parse(localStorage.getItem(`prismedia.assistant.${ASSISTANT_MODEL_ROLE.chat}.choice.api`) ?? "null"))
    .toEqual({ model: "vendor/large", effort: null, maxTokens: 4000 });
});

it("offers no choice on a connection that cannot do the work", () => {
  const values = { ...props(), assignment: { ...chat, role: ASSISTANT_MODEL_ROLE.utility }, providers: [api] };
  render(AssistantModelRow, { props: values });
  expect(screen.queryByRole("button", { name: /on ChatGPT/ })).toBeNull();
  expect(screen.getByText(/ChatGPT can’t do quick tasks work/)).toBeInTheDocument();
});
