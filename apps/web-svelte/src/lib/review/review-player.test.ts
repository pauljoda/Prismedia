import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ReviewPlayer } from "./review-player.svelte";
import type { ReviewSlide } from "./review-slides";

const slides = Array.from({ length: 4 }, () => ({ seconds: 5 }) as ReviewSlide);
const close = vi.fn();
let reduced = false;

beforeEach(() => {
  vi.useFakeTimers();
  close.mockClear();
  reduced = false;
  window.matchMedia = vi.fn(() => ({ matches: reduced })) as unknown as typeof window.matchMedia;
});
afterEach(() => vi.useRealTimers());

const press = (player: ReviewPlayer, key: string, target: EventTarget = document.body) => {
  const event = new KeyboardEvent("keydown", { key, cancelable: true });
  Object.defineProperty(event, "target", { value: target });
  player.onkeydown(event);
};

describe("ReviewPlayer", () => {
  it("turns its own pages and stops on the last", () => {
    const player = new ReviewPlayer(slides, close);
    player.tick(4.9);
    expect(player.index).toBe(0);
    player.tick(0.2);
    expect([player.index, player.elapsed]).toEqual([1, 0]);
    for (let turn = 0; turn < 10; turn++) player.tick(5);
    expect(player.index).toBe(3);
    expect(player.told(3)).toBe(1);
  });

  it("stands still while paused or held, and picks up where it was", () => {
    const player = new ReviewPlayer(slides, close);
    player.tick(3);
    player.hold("hidden", true);
    player.hold("press", true);
    player.hold("press", false);
    player.tick(30);
    player.hold("hidden", false);
    player.toggle();
    player.tick(30);
    expect([player.index, player.elapsed]).toEqual([0, 3]);
  });

  it("never turns by itself under Reduce Motion until asked to", () => {
    reduced = true;
    const player = new ReviewPlayer(slides, close);
    player.tick(60);
    expect(player.index).toBe(0);
    player.toggle();
    player.tick(5);
    expect(player.index).toBe(1);
  });

  it("lets a question answer before moving on", () => {
    const player = new ReviewPlayer(slides, close);
    player.answer = () => ((player.answer = null), true);
    player.next();
    expect(player.index).toBe(0);
    player.next();
    expect(player.index).toBe(1);
  });

  it("follows the keyboard but leaves Space to a focused control", () => {
    const player = new ReviewPlayer(slides, close);
    press(player, "ArrowRight");
    press(player, "End");
    press(player, "ArrowLeft");
    expect(player.index).toBe(2);
    press(player, " ", document.createElement("button"));
    expect(player.paused).toBe(false);
    press(player, " ");
    expect(player.paused).toBe(true);
    press(player, "Escape");
    expect(close).toHaveBeenCalledOnce();
  });

  it("goes on with a tap anywhere, and a held press only pauses until it is let go", () => {
    const player = new ReviewPlayer(slides, close);
    const stage = document.body.appendChild(document.createElement("div"));
    const release = player.gestures(stage);
    const pointer = (type: string, target: EventTarget, x: number, y = 100) =>
      target.dispatchEvent(Object.assign(new MouseEvent(type, { bubbles: true, clientX: x, clientY: y }), { pointerId: 1 }));

    pointer("pointerdown", stage, 5);
    pointer("pointerup", window, 5);
    expect(player.index).toBe(1);

    pointer("pointerdown", stage, 200);
    player.tick(60);
    vi.advanceTimersByTime(2000);
    pointer("pointerup", window, 200);
    expect([player.index, player.elapsed]).toEqual([1, 0]);
    player.tick(1);
    expect(player.elapsed).toBe(1);

    pointer("pointerdown", stage, 100);
    pointer("pointerup", window, 220);
    expect(player.index).toBe(0);
    release();
  });

  it("clears away old sheets, however fast the pages turn", () => {
    const player = new ReviewPlayer(slides, close);
    player.next();
    player.next();
    player.previous();
    player.next();
    expect(player.layers.length).toBeLessThanOrEqual(2);
    vi.runAllTimers();
    expect(player.layers.map((layer) => layer.index)).toEqual([2]);
  });
});
