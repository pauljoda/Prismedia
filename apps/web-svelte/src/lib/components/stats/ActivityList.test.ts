import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { beforeEach, expect, it, vi } from "vitest";
import { CAPABILITY_KIND, CONSUMPTION_EVENT_KIND, ENTITY_KIND, PROGRESS_UNIT } from "$lib/api/generated/codes";
import { historyHref, completeActivity } from "$lib/stats/personal-activity";
import ActivityList from "./ActivityList.svelte";

const api = vi.hoisted(() => ({
  fetchEntityShelf: vi.fn(), fetchEntityThumbnails: vi.fn(), fetchEntity: vi.fn(),
  getConsumptionHistory: vi.fn(), setContinueDismissed: vi.fn(), clearEntityShelfCache: vi.fn(),
  updateEntityProgress: vi.fn(), updateEntityConsumption: vi.fn(),
}));

vi.mock("$app/state", () => ({ page: { url: new URL("http://localhost/stats") } }));
vi.mock("$lib/api/entities", () => api);
vi.mock("$lib/api/generated/prismedia", () => api);
vi.mock("$lib/api/consumption", () => api);
vi.mock("$lib/entities/shelf-cache", () => api);

const movie = { id: "film", title: "In Transit", kind: ENTITY_KIND.movie, progress: 0.37 };
const event = {
  id: "entry", entityId: movie.id, entityTitle: movie.title, entityKind: movie.kind,
  kind: CONSUMPTION_EVENT_KIND.accessed, occurredAt: new Date().toISOString(),
};

beforeEach(() => {
  vi.resetAllMocks();
  api.fetchEntityThumbnails.mockResolvedValue([movie]);
  api.fetchEntityShelf.mockResolvedValue({ items: [movie], nextCursor: null });
});

it("keeps date drill-through aligned with grouped chart columns and partial days", () => {
  const window = { from: "2026-10-22T18:00:00.000Z", to: "2026-11-19T18:00:00.000Z" };
  const href = historyHref(window, { kind: movie.kind, eventKind: event.kind },
    { startDate: "2026-10-22", endDate: "2026-10-28" }, -300);
  const params = new URL(href, "http://localhost").searchParams;
  expect(params.get("from")).toBe(window.from);
  expect(params.get("to")).toBe("2026-10-29T05:00:00.000Z");
  expect(params.get("kind")).toBe(movie.kind);
  expect(params.get("eventKind")).toBe(event.kind);
});

it("pages by event, groups a shared day, and labels actions using current progress", async () => {
  api.getConsumptionHistory.mockResolvedValueOnce({ status: 200, data: { items: [event], hasMore: true } })
    .mockResolvedValueOnce({ status: 200, data: { items: [{ ...event, id: "second" }], hasMore: false } });
  api.fetchEntityThumbnails.mockResolvedValue([{ ...movie, progress: 1 }]);
  render(ActivityList, { history: true, hideNsfw: true });
  await fireEvent.click(await screen.findByRole("button", { name: "Load more" }));
  await waitFor(() => expect(screen.getAllByRole("button", { name: "Play again In Transit" })).toHaveLength(2));
  expect(screen.getAllByRole("heading", { name: /Today/ })).toHaveLength(1);
  expect(api.getConsumptionHistory.mock.calls[1][0]).toMatchObject({ offset: 1, hideNsfw: true });
});

it("dismisses one title without updating progress and invalidates Home only on success", async () => {
  api.setContinueDismissed.mockResolvedValue({ status: 204 });
  render(ActivityList, { history: false, hideNsfw: true });
  const trigger = await screen.findByRole("button", { name: "More actions for In Transit" });
  await fireEvent.keyDown(trigger, { key: "ArrowDown" });
  await fireEvent.click(await screen.findByRole("menuitem", { name: "Dismiss from Continue" }));
  await waitFor(() => expect(api.clearEntityShelfCache).toHaveBeenCalledOnce());
  expect(api.setContinueDismissed).toHaveBeenCalledWith(movie.id, { dismissed: true }, { hideNsfw: true });
  expect(api.updateEntityConsumption).not.toHaveBeenCalled();
  expect(api.updateEntityProgress).not.toHaveBeenCalled();
});

it("preserves a reading cursor when marking a book complete", async () => {
  const [thumbnail] = await api.fetchEntityThumbnails();
  const book = { ...thumbnail, kind: ENTITY_KIND.book };
  const cursor = { currentEntityId: movie.id, index: 12, total: 56, unit: PROGRESS_UNIT.page };
  api.fetchEntity.mockResolvedValue({ id: movie.id, capabilities: [{ kind: CAPABILITY_KIND.progress, ...cursor }] });
  await completeActivity(book, true);
  expect(api.updateEntityProgress).toHaveBeenCalledWith(movie.id, expect.objectContaining({ ...cursor, completed: true }));
});
