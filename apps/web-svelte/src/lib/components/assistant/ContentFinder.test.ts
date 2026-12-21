import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import ContentFinder from "./ContentFinder.svelte";

const api = vi.hoisted(() => ({
  checkContentFinder: vi.fn(async () => ({ status: 200, data: 4 })),
  getContentFinder: vi.fn(),
  configureContentFinder: vi.fn(async () => ({ status: 204 })),
}));
vi.mock("$lib/api/generated/prismedia", () => api);
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({}) }));
const defaults = { enabled: false, ready: true, callsToday: 0, dailyLimit: 25, recent: [], inspections: [] };

it("requires a background model to start but lets admins stop even after a provider is lost", async () => {
  api.getContentFinder.mockResolvedValueOnce({ status: 200, data: { ...defaults, ready: false } });
  const { unmount } = render(ContentFinder);
  await screen.findByText(/Choose a Background model/);
  expect(screen.getByRole("switch")).toBeDisabled();
  expect(api.configureContentFinder).not.toHaveBeenCalled();
  unmount();

  api.getContentFinder.mockResolvedValueOnce({ status: 200, data: defaults })
    .mockResolvedValue({ status: 200, data: { ...defaults, enabled: true, ready: false, callsToday: 1,
      recent: [{ title: "Evening Music", query: "Evening Music 1999", result: "Eligible match found", at: "2026-08-01T00:00:00Z" }] } });
  render(ContentFinder);
  const control = screen.getByRole("switch");
  await waitFor(() => expect(control).toBeEnabled());
  await fireEvent.click(control);
  expect(api.configureContentFinder).toHaveBeenCalledWith({ enabled: true });
  await fireEvent.click(await screen.findByRole("button", { name: "Recent activity" }));
  expect(await screen.findByText("Evening Music")).toBeVisible();
  await waitFor(() => expect(control).toBeEnabled());
  await fireEvent.click(control);
  expect(api.configureContentFinder).toHaveBeenLastCalledWith({ enabled: false });
});

it("reports how many searches were prioritized by a global check", async () => {
  api.getContentFinder.mockResolvedValue({ status: 200, data: { ...defaults, enabled: true } });
  render(ContentFinder);
  await fireEvent.click(await screen.findByRole("button", { name: "Check Now" }));
  expect(await screen.findByText(/Prioritized 4 monitors/)).toBeVisible();
});
