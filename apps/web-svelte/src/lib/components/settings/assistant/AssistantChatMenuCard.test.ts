import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { ASSISTANT_PROVIDER_KIND } from "$lib/api/generated/codes";
import AssistantChatMenuCard from "./AssistantChatMenuCard.svelte";

const api = vi.hoisted(() => ({ listAssistantChatModels: vi.fn(), saveAssistantChatModels: vi.fn() }));
vi.mock("$lib/api/generated/prismedia", () => api);
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ user: { id: "one" } }) }));

it("shares only the API model when ChatGPT is the default and refreshes the picker after each save", async () => {
  const provider = { id: "hosted", name: "Hosted", kind: ASSISTANT_PROVIDER_KIND.openRouter, enabled: true,
    hasApiKey: true, endpoint: null, egressCategories: [], updatedAt: "" };
  const model = { id: "example", name: "Example", capabilities: [], capabilitiesKnown: true, reasoningEfforts: [],
    description: null, contextLength: null, promptPricePerMillion: null, completionPricePerMillion: null };
  const shared = { ...model, providerId: provider.id, providerName: provider.name, model: model.id, isDefault: false };
  const personal = { ...shared, providerId: "private", providerName: "ChatGPT", isDefault: true, usesChatGptPlan: true };
  const initial = { status: 200, data: { options: [personal], defaultReasoningEffort: null } };
  api.listAssistantChatModels.mockResolvedValue(initial);
  api.saveAssistantChatModels.mockResolvedValueOnce({ status: 200, data: { options: [personal, shared] } })
    .mockResolvedValueOnce(initial);
  const onSaved = vi.fn();
  render(AssistantChatMenuCard, { props: { providers: [provider], required: [], revision: personal, onSaved,
    loadCatalog: vi.fn(), catalogs: { hosted: { providerId: provider.id, models: [model], error: null } } } });

  await fireEvent.click(await screen.findByRole("button", { name: "Choose model" }));
  await fireEvent.click(await screen.findByText(model.name));
  expect(onSaved).not.toHaveBeenCalled();
  await fireEvent.click(screen.getByRole("button", { name: "Add" }));
  await waitFor(() => expect(onSaved).toHaveBeenCalledTimes(1));
  expect(api.saveAssistantChatModels).toHaveBeenCalledWith({ models: [{ providerId: provider.id, model: model.id }] });
  await fireEvent.click(screen.getByRole("button", { name: "Remove Example" }));
  await waitFor(() => expect(onSaved).toHaveBeenCalledTimes(2));
  expect(api.saveAssistantChatModels).toHaveBeenLastCalledWith({ models: [] });
});
