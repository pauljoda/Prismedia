import { render, screen, waitFor } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import ReviewOffers from "./ReviewOffers.svelte";

const api = vi.hoisted(() => ({ fetchActivityReviewYears: vi.fn() }));
vi.mock("$lib/api/activity-review", () => api);

const links = () => screen.queryAllByRole("link").map((link) => link.getAttribute("href"));

it("puts the promoted year first and offers the earlier ones after it", async () => {
  api.fetchActivityReviewYears.mockResolvedValue({ promoted: 2026, earlier: [2025, 2023] });
  render(ReviewOffers, { hideNsfw: true });
  await waitFor(() => expect(links()).toEqual(["/stats/review?year=2026", "/stats/review?year=2025", "/stats/review?year=2023"]));
  expect(api.fetchActivityReviewYears).toHaveBeenCalledWith(true, expect.anything());
});

it.each([
  [{ promoted: null, earlier: [2025] }, ["/stats/review?year=2025"]],
  [{ promoted: null, earlier: [] }, []],
])("offers only what there is: %o", async (years, expected) => {
  api.fetchActivityReviewYears.mockResolvedValue(years);
  render(ReviewOffers, { hideNsfw: false });
  await waitFor(() => expect(links()).toEqual(expected));
  expect(screen.queryByRole("heading") !== null).toBe(years.earlier.length > 0);
});
