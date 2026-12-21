import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { afterEach, expect, it, vi } from "vitest";
import PictureScrubber from "./PictureScrubber.svelte";

vi.mock("@prismedia/ui-svelte", async (original) => ({
  ...await original<typeof import("@prismedia/ui-svelte")>(),
  loadTrickplayFrames: async () => [0, 10, 20].map((start, i) => ({
    start, end: start + 10, x: i * 160, y: 0, width: 160, height: 90, url: "/tiles.jpg",
  })),
}));

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

it("scrubs cached cells while a sharp frame is pending, cancels stale requests and filters locally", async () => {
  vi.stubGlobal("matchMedia", () => ({ matches: false, addEventListener() {}, removeEventListener() {} }));
  vi.stubGlobal("Image", class {
    onload?: () => void;
    set src(_url: string) { queueMicrotask(() => this.onload?.()); }
  });
  const drawImage = vi.fn();
  vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue({ drawImage } as unknown as CanvasRenderingContext2D);
  const fetch = vi.fn((_url: string, _init: RequestInit) => new Promise<Response>(() => {}));
  vi.stubGlobal("fetch", fetch);
  const props = { entityId: "episode", playlist: "/tiles.m3u8", duration: 30, time: 10,
    hideNsfw: true, pictureFilter: "", starting: false, onPlay: vi.fn() };
  const { container, rerender, unmount } = render(PictureScrubber, { props });

  await screen.findByText("Quick preview");
  expect(drawImage.mock.lastCall?.[1]).toBe(160);
  expect(fetch).not.toHaveBeenCalled();
  await waitFor(() => expect(fetch).toHaveBeenCalledTimes(1));
  expect(fetch.mock.calls[0][0]).toContain("seconds=10&hideNsfw=true");
  await rerender({ ...props, pictureFilter: "brightness(125%)" });
  expect(container.querySelector("canvas")?.style.filter).toBe("brightness(125%)");
  expect(fetch.mock.calls[0][1].signal?.aborted).toBe(false);
  await fireEvent.click(screen.getByRole("button", { name: "Next frame" }));
  expect(fetch.mock.calls[0][1].signal?.aborted).toBe(true);
  await waitFor(() => expect(drawImage.mock.lastCall?.[1]).toBe(320));
  await waitFor(() => expect(fetch).toHaveBeenCalledTimes(2));
  expect(fetch.mock.calls[1][0]).toContain("seconds=20");
  unmount();
  expect(fetch.mock.calls[1][1].signal?.aborted).toBe(true);
});

it("retries without a filmstrip and keeps the decoded still available when a later request fails", async () => {
  const drawImage = vi.fn();
  vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue({ drawImage } as unknown as CanvasRenderingContext2D);
  vi.stubGlobal("Image", class {
    naturalWidth = 1280;
    naturalHeight = 720;
    async decode() {}
  });
  const create = vi.fn(() => "blob:preview");
  const revoke = vi.fn();
  vi.stubGlobal("URL", class extends URL {
    static createObjectURL = create;
    static revokeObjectURL = revoke;
  });
  const fetch = vi.fn().mockResolvedValueOnce({ ok: false })
    .mockResolvedValueOnce({ ok: true, blob: async () => new Blob() }).mockResolvedValue({ ok: false });
  vi.stubGlobal("fetch", fetch);
  const props = { entityId: "episode", playlist: "", duration: 120, time: 40,
    hideNsfw: true, pictureFilter: "", starting: false, onPlay: vi.fn() };
  const { rerender } = render(PictureScrubber, { props });
  await fireEvent.click(await screen.findByRole("button", { name: "Retry frame" }));
  const canvas = await screen.findByLabelText("Picture preview at 0:40");
  expect(canvas.getAttribute("width")).toBe("1280");
  expect(revoke).toHaveBeenCalledWith("blob:preview");
  await rerender({ ...props, time: 60 });
  await screen.findByRole("button", { name: "Retry frame" });
  expect(screen.getByText("Last frame")).toBeTruthy();
  expect(drawImage).toHaveBeenCalledTimes(1);
  await fireEvent.click(screen.getByRole("button", { name: "Play from here" }));
  expect(props.onPlay).toHaveBeenCalledOnce();
});
