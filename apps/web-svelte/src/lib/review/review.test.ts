import { describe, expect, it } from "vitest";
import { ACTIVITY_REVIEW_CARD_KIND, ACTIVITY_REVIEW_MEASURE, CONSUMPTION_EVENT_KIND, ENTITY_KIND } from "$lib/api/generated/codes";
import type { ReviewResponse } from "$lib/api/activity-review";
import { Review, type ReviewCard } from "./review";
import { daysAround, tellReview } from "./review-slides";
import { ReviewMeasure, inDays, percent, spokenRange } from "./review-words";
import { readReviewWindow, reviewHref } from "./review-window";

const params = (href: string) => new URL(href, "http://localhost").searchParams;

describe("review addresses", () => {
  it("bring back exactly the window and filters they were made from", () => {
    const window = { from: "2026-11-23T17:28:40.785+00:00", to: "2026-12-23T17:28:40.785+00:00", kind: ENTITY_KIND.movie, eventKind: CONSUMPTION_EVENT_KIND.completed };
    expect(readReviewWindow(params(reviewHref(window)))).toEqual(window);
    expect(readReviewWindow(params(reviewHref({ year: 2025 })))).toEqual({ year: 2025 });
  });

  it.each(["", "?year=soon", "?from=2026-01-01", "?from=2026-02-01&to=2026-01-01"])("name no period in %s", (query) => {
    expect(readReviewWindow(new URLSearchParams(query))).toBeNull();
  });
});

describe("review wording", () => {
  it("never rounds a short period up to hours it did not have", () => {
    const time = ReviewMeasure.of(ACTIVITY_REVIEW_MEASURE.time);
    expect(time.figure(2 * 3600 + 34 * 60)).toEqual({ value: 154, unit: "minutes" });
    expect(time.figure(477 * 3600)).toEqual({ value: 477, unit: "hours" });
    expect(ReviewMeasure.of(ACTIVITY_REVIEW_MEASURE.completed).figure(1)).toEqual({ value: 1, unit: "finish" });
  });

  it("says small shares and whole days truthfully", () => {
    expect(percent(0.002)).toBe("less than 1%");
    expect(inDays(47 * 3600)).toBeNull();
    expect(inDays(477 * 3600)).toBe("19 days and 21 hours");
  });

  it("names both years only when a range has two", () => {
    expect(spokenRange("2026-11-23", "2026-12-23").match(/2026/g)).toHaveLength(1);
    expect(spokenRange("2025-12-01", "2026-01-15")).toMatch(/2025.*2026/);
  });
});

describe("a told review", () => {
  const film = { id: "film", kind: ENTITY_KIND.movie, title: "In Transit", creator: null, coverUrl: "/film.jpg" };
  const response = {
    year: null, firstDay: "2026-12-01", lastDay: "2026-12-10", totalDays: 10, measure: ACTIVITY_REVIEW_MEASURE.time, kind: null, eventKind: null,
    titles: [film],
    cards: [
      { kind: ACTIVITY_REVIEW_CARD_KIND.opening, kinds: [ENTITY_KIND.movie], titleCount: 1 },
      { kind: ACTIVITY_REVIEW_CARD_KIND.favorite, entry: { titleId: "film", amount: 5400, activeDays: 1 }, share: 1, finishedDays: 1, choices: [] },
    ],
  } as unknown as ReviewResponse;

  it("keeps the server's order and says each card in words", () => {
    const slides = tellReview(new Review(response));
    expect(slides.map((slide) => slide.card.kind)).toEqual(response.cards.map((card) => card.kind));
    expect(slides[0].spoken).toContain("1 title: movies.");
    expect(slides[1].spoken).toBe("In Transit: 1 hour 30 minutes, 100% of your time.");
  });

  it("still shows a title the library no longer has a thumbnail for", () => {
    expect(new Review(response).title("film")).toMatchObject({ small: "/film.jpg", large: "/film.jpg" });
  });
});

it("a long streak calendar always keeps the run in view", () => {
  const card = (firstDay: string, lastDay: string) => ({
    firstDay, lastDay, days: [{ day: "2023-01-01", amount: 1 }, { day: firstDay, amount: 1 }, { day: lastDay, amount: 1 }, { day: "2026-12-01", amount: 1 }],
  }) as unknown as ReviewCard<"streak">;
  for (const run of [["2023-02-01", "2023-02-10"], ["2025-03-01", "2025-03-10"], ["2026-11-20", "2026-11-29"]]) {
    const days = daysAround(card(run[0], run[1]));
    expect(days.length).toBeLessThanOrEqual(380);
    expect(days.filter((day) => day.inRun)).toHaveLength(10);
  }
});
