import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { afterEach, expect, it, vi } from "vitest";
import { AssistantContextStore } from "$lib/assistant/assistant-context.svelte";
import { ENTITY_KIND } from "$lib/entities/entity-codes";
import AssistantContextPicker from "./AssistantContextPicker.svelte";

const search = vi.hoisted(() => vi.fn());
vi.mock("$lib/api/entities", async importOriginal => ({ ...await importOriginal<typeof import("$lib/api/entities")>(), fetchEntities: search }));
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));
vi.mock("$lib/assistant/assistant-session.svelte", () => ({ useAssistantSession: () => ({ artwork: { get: () => null } }) }));

afterEach(cleanup);

it("adds multiple library search results by keyboard and pointer without navigating or duplicating context", async () => {
  const context = new AssistantContextStore();
  const onclose = vi.fn();
  const items = ["Dawn", "Dusk", "Daylight"].map((title, index) => ({
    id: String(index), title, kind: index === 2 ? ENTITY_KIND.videoEpisode : ENTITY_KIND.movie, subtitle: "2026", meta: [], coverUrl: null,
  }));
  context.publish(items[0]);
  search.mockResolvedValueOnce({ items: items.slice(0, 2), nextCursor: "page2" })
    .mockResolvedValueOnce({ items: items.slice(1), nextCursor: null });
  render(AssistantContextPicker, { props: { context, onclose } });
  const input = screen.getByRole("combobox", { name: "Search library" });
  await waitFor(() => expect(input).toHaveFocus());
  await fireEvent.input(input, { target: { value: " d " } });
  const option = await screen.findByRole("option", { name: /Dusk/ });
  expect(search).toHaveBeenCalledWith(expect.objectContaining({
    query: "d", hideNsfw: true, kind: expect.stringContaining(ENTITY_KIND.videoEpisode),
  }), expect.objectContaining({ signal: expect.any(AbortSignal) }));
  expect(screen.queryByRole("option", { name: /Dawn/ })).toBeNull();
  await waitFor(() => expect(input.getAttribute("aria-activedescendant")).toBe(option.id));
  await fireEvent.keyDown(input, { key: "Enter" });
  expect(screen.queryByRole("option", { name: /Dusk/ })).toBeNull();
  await fireEvent.click(screen.getByRole("button", { name: "Show more" }));
  await fireEvent.click(await screen.findByRole("option", { name: /Daylight/ }));
  expect(context.pending.map(item => item.id)).toEqual(["0", "1", "2"]);
  await fireEvent.click(screen.getByRole("button", { name: /Remove Dawn/ }));
  expect(screen.getByRole("option", { name: /Dawn/ })).toBeTruthy();
  await fireEvent.click(screen.getByRole("button", { name: "Done" }));
  expect(onclose).toHaveBeenCalledOnce();
  expect(context.take()).toMatchObject({ entityId: "1", additionalEntityIds: ["2"] });
});
