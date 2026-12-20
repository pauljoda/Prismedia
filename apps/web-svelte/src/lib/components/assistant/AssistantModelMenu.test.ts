import { fireEvent, render, screen, within } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { ASSISTANT_MODEL_CAPABILITY } from "$lib/api/generated/codes";
import AssistantModelMenu from "./AssistantModelMenu.svelte";
import AssistantSuggestions from "./AssistantSuggestions.svelte";

vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ user: { id: "one" } }) }));

it("keeps inexpensive catalog results reachable by lab, search, price and favorite", async () => {
  const model = {
    providerId: "p", providerName: "Test", model: "openai/gpt-6-luna", name: "OpenAI: GPT-6 Luna",
    isDefault: false, promptPricePerMillion: 0.1, completionPricePerMillion: 0.5, reasoningEfforts: [],
    capabilitiesKnown: true, capabilities: [ASSISTANT_MODEL_CAPABILITY.tools], contextLength: null,
  };
  const onchoose = vi.fn();
  render(AssistantModelMenu, { props: {
    options: [model, { ...model, model: "openai/other", name: "OpenAI: Other", promptPricePerMillion: 2 }], selected: null, onchoose,
  } });
  await fireEvent.click(screen.getByRole("button", { name: "Choose model" }));
  await fireEvent.click(await screen.findByRole("button", { name: "OpenAI" }));
  await fireEvent.click(screen.getByRole("button", { name: "Filters" }));
  await fireEvent.click(screen.getByText("Under $1 input / 1M"));
  expect(screen.queryByText("Other")).toBeNull();
  await fireEvent.input(screen.getByPlaceholderText("Search models…"), { target: { value: "luna openai" } });
  expect(screen.getByText("$0.10 in · $0.50 out")).toBeVisible();
  await fireEvent.click(screen.getByRole("button", { name: /Favorite OpenAI: GPT-6 Luna/ }));
  await fireEvent.click(screen.getByRole("button", { name: "Favorites" }));
  await fireEvent.click(screen.getByText("GPT-6 Luna"));
  expect(onchoose).toHaveBeenCalledWith(expect.objectContaining({ model: model.model }), null);
});

it("groups personal subscriptions under OpenAI without advertising a free API rate", async () => {
  const model = {
    providerId: "plan", providerName: "ChatGPT · Example", model: "model", name: "Personal model", usesChatGptPlan: true,
    isDefault: false, promptPricePerMillion: null, completionPricePerMillion: null, reasoningEfforts: [],
    capabilitiesKnown: true, capabilities: [ASSISTANT_MODEL_CAPABILITY.tools], contextLength: null,
  };
  render(AssistantModelMenu, { props: { options: [model], selected: null, onchoose: vi.fn() } });
  await fireEvent.click(screen.getByRole("button", { name: "Choose model" }));
  await fireEvent.click(await screen.findByRole("button", { name: "OpenAI" }));
  expect(screen.getByText("ChatGPT plan")).toBeVisible();
  expect(screen.queryByText("Price unavailable")).toBeNull();
});

it("filters identical models by billing and connection without changing the active route until a model is chosen", async () => {
  const api = {
    providerId: "one", providerName: "Primary", model: "gpt-example", name: "Example",
    isDefault: true, promptPricePerMillion: 0.2, completionPricePerMillion: 1, reasoningEfforts: [],
    capabilitiesKnown: true, capabilities: [ASSISTANT_MODEL_CAPABILITY.tools], contextLength: null,
  };
  const second = { ...api, providerId: "two", providerName: "Secondary", isDefault: false };
  const plan = { ...second, providerId: "three", providerName: "Personal", usesChatGptPlan: true,
    promptPricePerMillion: null, completionPricePerMillion: null };
  const onchoose = vi.fn();
  const { rerender } = render(AssistantModelMenu, { props: { compact: true, options: [api, second, plan], selected: api, onchoose } });
  await fireEvent.click(screen.getByRole("button", { name: /Choose model, Example on Primary, API key/ }));
  const filters = within(await screen.findByRole("group", { name: "Filter by billing" }));
  const rows = within(screen.getByRole("group", { name: "Available models" }));
  await fireEvent.click(screen.getByRole("button", { name: "Filters" }));
  await fireEvent.click(screen.getByText("Under $1 input / 1M"));
  await fireEvent.click(filters.getByText("ChatGPT plan"));
  expect(rows.getByText("Example")).toBeVisible();
  expect(screen.getByText("Still using Primary")).toBeVisible();
  expect(onchoose).not.toHaveBeenCalled();
  await fireEvent.click(rows.getByText("Example"));
  expect(onchoose).toHaveBeenCalledWith(plan, null);
  await rerender({ selected: plan });
  expect(screen.getByRole("button", { name: /Choose model, Example on Personal, ChatGPT plan/ })).toBeVisible();

  await fireEvent.click(filters.getByText("API key"));
  expect(rows.getAllByText("Example")).toHaveLength(2);
  const select = screen.getByLabelText("Filter by connection");
  await fireEvent.keyDown(select, { key: "Enter" });
  const option = await screen.findByRole("option", { name: "Secondary" });
  await fireEvent.pointerUp(option, { pointerType: "mouse" });
  expect(rows.getByText("Example")).toBeVisible();
  await fireEvent.click(rows.getByText("Example"));
  expect(onchoose).toHaveBeenLastCalledWith(second, null);
});

it("rotates suggestions and inserts the complete prompt only on selection", async () => {
  const onpick = vi.fn();
  render(AssistantSuggestions, { props: { entity: null, onpick } });
  const first = screen.getAllByRole("button")[1].textContent;
  await fireEvent.click(screen.getByRole("button", { name: "Shuffle" }));
  expect(onpick).not.toHaveBeenCalled();
  const card = screen.getAllByRole("button")[1];
  expect(card.textContent).not.toBe(first);
  await fireEvent.click(card);
  expect(card.textContent).toContain(onpick.mock.calls[0][0]);
});
