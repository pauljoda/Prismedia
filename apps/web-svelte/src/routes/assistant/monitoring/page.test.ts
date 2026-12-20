import { fireEvent, render, screen } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { ACQUISITION_STATUS } from "$lib/api/generated/codes";
import Monitoring from "./+page.svelte";

vi.mock("$app/state", () => ({ page: { url: new URL("http://localhost/assistant/monitoring") } }));
const api = vi.hoisted(() => ({ listSeriesOptimizations: vi.fn(), getSeriesOptimization: vi.fn() }));
vi.mock("$lib/api/generated/prismedia", () => api);
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ isAdmin: true, ai: { enabled: true, upgradeReady: true } }) }));
vi.mock("$lib/stores/app-chrome.svelte", () => ({ useAppChrome: () => ({ setBreadcrumbs: vi.fn() }) }));

it("filters approved series locally and expands review without offering enrollment", async () => {
  const plan = { seriesId: "one", title: "Night Sky", running: false, caughtUp: true, preferences: { enabled: true },
    history: [], changes: [] };
  api.listSeriesOptimizations.mockResolvedValue({ status: 200, data: [plan,
    { ...plan, seriesId: "two", title: "Blue Sky", caughtUp: false, changes: [{ status: ACQUISITION_STATUS.manualImportRequired }] }] });
  api.getSeriesOptimization.mockResolvedValue({ status: 200, data: plan });
  render(Monitoring);
  expect(await screen.findByRole("button", { name: /Blue Sky.*Needs review/ })).toBeVisible();
  await fireEvent.input(screen.getByLabelText("Filter monitored series"), { target: { value: "night" } });
  expect(screen.queryByText("Blue Sky")).toBeNull();
  await fireEvent.click(screen.getByRole("button", { name: /Night Sky/ }));
  expect(await screen.findByRole("link", { name: /Manage on series/ })).toBeVisible();
  expect(screen.queryByText("Review plan")).toBeNull();
  expect(api.listSeriesOptimizations).toHaveBeenCalledTimes(1);
});
