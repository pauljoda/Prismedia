import { describe, expect, it } from "vitest";
import { barLabels, contains, dayBars, portionOf, routeLine, scopeFrom, shownYears, timelineHref } from "./photo-places";

describe("photo places", () => {
  it("opens the Timeline with the photos of a place", () => {
    const area = { west: 177.4, south: -17.8, east: -179.9, north: -16.1 };
    const href = timelineHref({ area, days: { from: "2025-05-12", to: "2025-05-14" }, name: "Fiji", select: true });
    const scope = scopeFrom(new URL(href, "http://localhost").searchParams);

    expect(scope).toEqual({
      filters: { area: "177.4,-17.8,-179.9,-16.1", takenFrom: "2025-05-12", takenTo: "2025-05-14" },
      days: { from: "2025-05-12", to: "2025-05-14" },
      name: "Fiji",
      selected: true,
    });
    expect(scopeFrom(new URLSearchParams("from=tomorrow"))).toBeNull();
    expect(contains(area, -17, 179)).toBe(true);
    expect(contains(area, -17, 0)).toBe(false);
  });

  it("draws a route across the 180th meridian the short way", () => {
    expect(routeLine([
      { latitude: -36.8, longitude: 174.8 },
      { latitude: -13.8, longitude: -171.8 },
      { latitude: -17.7, longitude: 177.4 },
    ])).toEqual([[174.8, -36.8], [188.2, -13.8], [177.4, -17.7]]);
  });

  it("counts every photo in exactly one bar", () => {
    const days = [
      { date: "2024-02-29", count: 3 },
      { date: "2024-12-31", count: 2 },
      { date: "2025-01-01", count: 4 },
    ];
    const all = shownYears(days, null)!;
    const bars = dayBars(days, all, 40);

    expect(all).toEqual({ from: "2024-01-01", to: "2025-12-31" });
    expect(bars.length).toBeLessThanOrEqual(40);
    expect(bars.reduce((total, { count }) => total + count, 0)).toBe(9);
    expect([bars[0].days.from, bars[bars.length - 1].days.to]).toEqual(["2024-01-01", "2025-12-31"]);

    const year = shownYears(days, { from: "2024-02-28", to: "2024-03-02" })!;
    expect(dayBars(days, year, 60).reduce((total, { count }) => total + count, 0)).toBe(5);
    expect(portionOf(year, year)).toEqual({ start: 0, end: 1 });
    expect(barLabels(year)).toHaveLength(12);
    expect(barLabels(all).map(({ label }) => label)).toEqual(["2024", "2025"]);
  });
});
