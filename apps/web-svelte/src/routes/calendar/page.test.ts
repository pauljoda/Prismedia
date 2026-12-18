import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/svelte";
import { afterEach, beforeAll, describe, expect, it, vi } from "vitest";
import { ACQUISITION_STATUS, DATE_PRECISION, ENTITY_DATE_TYPE, ENTITY_KIND } from "$lib/api/generated/codes";
import type { MonitorView, ReleaseCalendarEvent } from "$lib/api/generated/model";
import { fetchReleaseCalendar } from "$lib/api/release-calendar";
import { startMonitor } from "$lib/api/monitors";
import { localDateKey } from "$lib/calendar/release-calendar";
import Page from "./+page.svelte";

vi.mock("$lib/api/release-calendar", () => ({
  fetchReleaseCalendar: vi.fn(),
}));

vi.mock("$lib/api/monitors", () => ({ startMonitor: vi.fn() }));
vi.mock("$lib/components/acquisitions/AcquisitionPanel.svelte",
  () => import("$lib/components/acquisitions/DownloadsAcquisitionPanel.test-stub.svelte"));

vi.mock("$lib/nsfw/store.svelte", () => ({
  useNsfw: () => ({ mode: "off" }),
}));

const mockedFetchReleaseCalendar = vi.mocked(fetchReleaseCalendar);

function seasonEvent(index: number, date: string): ReleaseCalendarEvent {
  return {
    entityId: `season-${index}`,
    monitorId: `monitor-${index}`,
    acquisitionId: null,
    kind: ENTITY_KIND.videoSeason,
    title: `Season ${index}`,
    parentEntityId: "series-1",
    parentKind: ENTITY_KIND.videoSeries,
    parentTitle: "It's Always Sunny in Philadelphia",
    grandparentTitle: null,
    dateType: ENTITY_DATE_TYPE.air,
    value: date,
    date,
    precision: DATE_PRECISION.day,
    acquisitionStatus: null,
    isSearchGate: false,
    searchNotBefore: null,
    isSearchEligible: null,
    posterUrl: null,
  };
}

beforeAll(() => {
  HTMLDialogElement.prototype.showModal = function showModal() {
    this.open = true;
  };
  HTMLDialogElement.prototype.close = function close() {
    this.open = false;
    this.dispatchEvent(new Event("close"));
  };
});

describe("release calendar page", () => {
  afterEach(async () => {
    cleanup();
    // The shared dialog releases its body scroll lock asynchronously after unmount.
    await waitFor(() => expect(document.body.style.overflow).not.toBe("hidden"));
    mockedFetchReleaseCalendar.mockReset();
    vi.mocked(startMonitor).mockReset();
  });

  it("searches the series title and clears an unmatched filter", async () => {
    mockedFetchReleaseCalendar.mockImplementation(async (start) => [
      { ...seasonEvent(1, start), grandparentTitle: "Night Signal" },
      seasonEvent(2, start),
    ]);
    render(Page);
    await screen.findAllByText(/Season 2/);
    const search = screen.getByLabelText("Search releases");
    await fireEvent.input(search, { target: { value: "signal" } });
    expect(screen.queryAllByText(/Season 2/)).toHaveLength(0);
    expect(screen.getAllByText(/Season 1/).length).toBeGreaterThan(0);
    await fireEvent.input(search, { target: { value: "unmatched" } });
    await fireEvent.click(screen.getByRole("button", { name: "Clear filters" }));
    expect(await screen.findAllByText(/Season 2/)).not.toHaveLength(0);
  });

  it("drops the previous releases when another month fails to load", async () => {
    mockedFetchReleaseCalendar
      .mockImplementationOnce(async (start) => [seasonEvent(1, start)])
      .mockRejectedValueOnce(new Error("Calendar unavailable"));
    render(Page);
    await screen.findAllByText(/Season 1/);
    await fireEvent.click(screen.getByRole("button", { name: "Next month" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Calendar unavailable");
    expect(screen.queryAllByText(/Season 1/)).toHaveLength(0);
  });

  it("starts Upcoming today, respects visibility and keeps imprecise dates out of day selection", async () => {
    mockedFetchReleaseCalendar.mockImplementation(async (start, end) => [
      seasonEvent(1, end),
      { ...seasonEvent(2, start), precision: DATE_PRECISION.month },
      { ...seasonEvent(3, start), precision: DATE_PRECISION.year },
    ]);
    render(Page);
    await screen.findAllByText(/Season 1/);
    await fireEvent.click(screen.getByRole("button", { name: "Week" }));
    await fireEvent.click(await screen.findByRole("button", { name: /, 1 release$/ }));
    expect(screen.queryByText(/Season 2/)).toBeNull();
    await fireEvent.input(screen.getByLabelText("Search releases"), { target: { value: "Philadelphia" } });
    expect(await screen.findByText(/Season 2/)).toBeInTheDocument();
    await fireEvent.click(screen.getByRole("button", { name: "Upcoming" }));
    expect(await screen.findAllByText("Date to be announced")).toHaveLength(2);
    expect(mockedFetchReleaseCalendar).toHaveBeenLastCalledWith(localDateKey(new Date()), expect.any(String),
      expect.objectContaining({ hideNsfw: true }));
  });

  it("distinguishes a search gate from availability and monitors the existing request across its milestones", async () => {
    mockedFetchReleaseCalendar.mockImplementation(async (start) => {
      const event = {
        ...seasonEvent(1, start), acquisitionId: "request-1", monitorId: null,
        acquisitionStatus: ACQUISITION_STATUS.waitingForRelease, isSearchGate: true, isSearchEligible: true,
      };
      return [event, { ...event, dateType: ENTITY_DATE_TYPE.premiere, isSearchGate: false }];
    });
    vi.mocked(startMonitor).mockResolvedValue({ id: "monitor-1" } as MonitorView);
    render(Page);
    expect(await screen.findByText("Search ready")).toBeInTheDocument();
    expect(screen.getAllByText("Waiting for release")).toHaveLength(2);
    expect(screen.queryByText("In library")).toBeNull();
    await fireEvent.click(screen.getAllByRole("button", { name: /^Monitor / })[0]);
    expect(await screen.findAllByText("Monitored")).toHaveLength(2);
    expect(startMonitor).toHaveBeenCalledExactlyOnceWith("request-1");
    await fireEvent.click(screen.getAllByRole("button", { name: /^Request details for/ })[0]);
    expect(await screen.findByText("Details for request-1")).toBeInTheDocument();
  });

  it("links nested seasons and reveals every event from a crowded day", async () => {
    mockedFetchReleaseCalendar.mockImplementation(async (start) =>
      Array.from({ length: 6 }, (_, index) => seasonEvent(index + 1, start)));

    render(Page);

    const overflow = await screen.findByRole("button", { name: /Show all 6 events for/ });
    await fireEvent.click(overflow);

    const dialog = await screen.findByRole("dialog", { name: /Release events for/ });
    const eventLinks = within(dialog).getAllByRole("link");
    expect(eventLinks).toHaveLength(6);
    expect(eventLinks[0].querySelector("[title]")).toHaveAttribute(
      "title",
      "It's Always Sunny in Philadelphia · Season 1",
    );
    expect(eventLinks[0]).toHaveAttribute("href", "/series/series-1/seasons/season-1");
    expect(eventLinks[5]).toHaveAttribute("href", "/series/series-1/seasons/season-6");
  });
});
