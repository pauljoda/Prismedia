import { describe, expect, it } from "vitest";
import { ENTITY_DATE_TYPE, ENTITY_KIND } from "$lib/api/generated/codes";
import {
  CALENDAR_VIEWS,
  calendarDayEventSlice,
  releaseCalendarRange,
  shiftCalendarRange,
  localDateKey,
  monthGridRange,
  releaseCalendarEventHref,
  releaseCalendarEventTitle,
  releaseDateLabel,
} from "./release-calendar";

describe("release calendar", () => {
  it("builds a complete Sunday-to-Saturday grid around the visible month", () => {
    const range = monthGridRange(new Date(2026, 7, 1, 12));

    expect(range.start).toBe("2026-07-26");
    expect(range.end).toBe("2026-09-05");
    expect(range.days).toHaveLength(42);
  });

  it("keeps paged weeks and rolling 30-day ranges contiguous across clock and month changes", () => {
    const anchor = new Date(2026, 2, 7, 23, 45);
    const week = releaseCalendarRange(CALENDAR_VIEWS.week, anchor);
    expect(week.start).toBe("2026-03-01");
    expect(week.end).toBe("2026-03-07");
    const agenda = releaseCalendarRange(CALENDAR_VIEWS.upcoming, anchor);
    expect(agenda.start).toBe("2026-03-07");
    expect(agenda.end).toBe("2026-04-05");
    expect(agenda.days).toHaveLength(30);
    expect(localDateKey(shiftCalendarRange(CALENDAR_VIEWS.upcoming, anchor, 1))).toBe("2026-04-06");
    expect(localDateKey(shiftCalendarRange(CALENDAR_VIEWS.month, new Date(2026, 0, 31), 1))).toBe("2026-02-01");
  });

  it("keeps calendar keys in local date space", () => {
    expect(localDateKey(new Date(2026, 0, 2, 0, 5))).toBe("2026-01-02");
  });

  it("labels generated semantic milestones", () => {
    expect(releaseDateLabel(ENTITY_DATE_TYPE.streamingRelease)).toBe("Streaming release");
  });

  it("adds parent context and resolves nested season links", () => {
    const season = {
      entityId: "season-15",
      kind: ENTITY_KIND.videoSeason,
      title: "Season 15",
      parentEntityId: "series-1",
      parentKind: ENTITY_KIND.videoSeries,
      parentTitle: "It's Always Sunny in Philadelphia",
      grandparentTitle: null,
    };

    expect(releaseCalendarEventTitle(season)).toBe("It's Always Sunny in Philadelphia · Season 15");
    expect(releaseCalendarEventHref(season)).toBe("/series/series-1/seasons/season-15");
  });

  it("includes the series title on episode entries", () => {
    const episode = {
      entityId: "episode-2",
      kind: ENTITY_KIND.videoEpisode,
      title: "Curiouser and Curiouser",
      parentEntityId: "season-4",
      parentKind: ENTITY_KIND.videoSeason,
      parentTitle: "Season 4",
      grandparentTitle: "Ted Lasso",
    };

    expect(releaseCalendarEventTitle(episode)).toBe(
      "Ted Lasso · Season 4 · Curiouser and Curiouser",
    );
  });

  it("bounds crowded month cells and reports every hidden event", () => {
    const events = Array.from({ length: 12 }, (_, index) => `event-${index + 1}`);

    expect(calendarDayEventSlice(events)).toEqual({
      visible: ["event-1", "event-2", "event-3"],
      hiddenCount: 9,
    });
  });
});
