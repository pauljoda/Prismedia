import { fireEvent, render, screen } from "@testing-library/svelte";
import { beforeEach, expect, it, vi } from "vitest";
import { ASSISTANT_EGRESS_CATEGORY, ASSISTANT_MODEL_ROLE, ASSISTANT_PROVIDER_KIND } from "$lib/api/generated/codes";
import AssistantModelRow from "./AssistantModelRow.svelte";

vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ isAdmin: true, ai: { enabled: true } }) }));

const plan = { id: "plan", name: "ChatGPT", kind: ASSISTANT_PROVIDER_KIND.chatGpt, enabled: true, hasApiKey: true,
  endpoint: null, updatedAt: "", egressCategories: [ASSISTANT_EGRESS_CATEGORY.metadata] };
const api = { ...plan, id: "api", name: "Hosted", kind: ASSISTANT_PROVIDER_KIND.openRouter };
const chat = { role: ASSISTANT_MODEL_ROLE.chat, providerId: "api", model: "vendor/large", reasoningEffort: null,
  maxOutputTokens: 4000, requiredCapabilities: [], fallbackRole: null };
const catalogs = { api: { providerId: "api", models: [], error: null }, plan: { providerId: "plan", models: [], error: null } };

beforeEach(() => localStorage.clear());

it("labels the billing in use and opens the editor on the other connection when nothing is remembered", async () => {
  const onSave = vi.fn(async () => null);
  render(AssistantModelRow, { props: { assignment: chat, providers: [plan, api], catalogs, loadCatalog: vi.fn(), onSave } });
  expect(screen.getByRole("radio", { name: /API key/ })).toHaveAttribute("aria-checked", "true");
  await fireEvent.click(screen.getByRole("radio", { name: /ChatGPT plan/ }));
  expect(onSave).not.toHaveBeenCalled();
  expect(screen.getByRole("radio", { name: /ChatGPT, ChatGPT plan/ })).toHaveAttribute("aria-checked", "true");
});

it("switches back to a remembered model in one step without touching the other connection", async () => {
  localStorage.setItem(`prismedia.assistant.${ASSISTANT_MODEL_ROLE.chat}.choice.plan`, JSON.stringify({ model: "plan-model", effort: null, maxTokens: null }));
  const onSave = vi.fn(async () => null);
  render(AssistantModelRow, { props: { assignment: chat, providers: [plan, api], catalogs, loadCatalog: vi.fn(), onSave } });
  await fireEvent.click(screen.getByRole("radio", { name: /ChatGPT plan/ }));
  expect(onSave).toHaveBeenCalledWith(ASSISTANT_MODEL_ROLE.chat, "plan", "plan-model", null, null);
  expect(JSON.parse(localStorage.getItem(`prismedia.assistant.${ASSISTANT_MODEL_ROLE.chat}.choice.api`) ?? "null"))
    .toEqual({ model: "vendor/large", effort: null, maxTokens: 4000 });
});
