import { SvelteSet } from "svelte/reactivity";
import { prefersReducedMotion } from "@prismedia/ui-svelte";
import type { ReviewSlide } from "./review-slides";

/** One slide on the table. Turning a page lays a new sheet on the old one, or slides the top one away. */
export interface ReviewLayer {
  key: number;
  index: number;
  /** Uncovered rather than laid down, so its contents are simply there. */
  still: boolean;
  leaving: boolean;
}

/** How long a covered or departing sheet stays drawn. */
const COVERED_MS = 1100;
const DEPARTED_MS = 420;
/** A press shorter than this goes on; a longer one only held the story still until it was let go. */
const TAP_MS = 280;
const SWIPE_PX = 48;
const PULL_DOWN_PX = 110;

/** Tells a review's slides one after another, at the viewer's pace or its own. */
export class ReviewPlayer {
  // #region Variables

  public index = $state(0);
  /** Seconds the current slide has been shown for. */
  public elapsed = $state(0);
  /** Reduce Motion starts paused: nothing changes until the viewer says so. */
  public paused = $state(prefersReducedMotion());
  public layers = $state<ReviewLayer[]>([]);
  /** A slide that asks something first gets the next turn; it returns true when it used it. */
  public answer: (() => boolean) | null = $state(null);

  private readonly holds = new SvelteSet<string>();
  private nextKey = 1;

  public readonly slide = $derived.by(() => this.slides[this.index]);
  public readonly isFirst = $derived.by(() => this.index === 0);
  public readonly isLast = $derived.by(() => this.index === this.slides.length - 1);
  /** Whether time is passing. The last slide stays. */
  public readonly running = $derived.by(() => !this.paused && this.holds.size === 0 && !this.isLast);

  // #endregion

  // #region Constructors

  constructor(
    public readonly slides: readonly ReviewSlide[],
    private readonly close: () => void,
  ) {
    this.layers = [{ key: 0, index: 0, still: false, leaving: false }];
  }

  // #endregion

  // #region Actions - Turning

  public next = (): void => {
    if (this.answer?.()) return;
    if (!this.isLast) this.show(this.index + 1);
  };

  public previous = (): void => {
    if (this.isFirst) this.elapsed = 0;
    else this.show(this.index - 1);
  };

  public show(index: number): void {
    if (index === this.index || index < 0 || index >= this.slides.length) return;
    const forward = index > this.index;
    const top = this.layers.findLast((layer) => !layer.leaving)!;
    const sheet = { key: this.nextKey++, index, still: !forward, leaving: false };
    this.layers = forward ? [top, sheet] : [sheet, { ...top, leaving: true }];
    this.index = index;
    this.elapsed = 0;
    this.answer = null;
    setTimeout(() => {
      this.layers = this.layers.filter((layer) => layer.key !== top.key);
    }, forward ? COVERED_MS : DEPARTED_MS);
  }

  public toggle = (): void => {
    this.paused = !this.paused;
  };

  // #endregion

  // #region Actions - Time

  /** Keeps the story still for as long as a reason stands, such as a finger on it or a hidden tab. */
  public hold(reason: string, held: boolean): void {
    if (held) this.holds.add(reason);
    else this.holds.delete(reason);
  }

  /** Lets some seconds pass. */
  public tick(seconds: number): void {
    if (!this.running) return;
    this.elapsed += seconds;
    if (this.elapsed >= this.slide.seconds) this.next();
  }

  /** How far a slide has been told, 0 through 1. */
  public told(index: number): number {
    if (index !== this.index) return index < this.index ? 1 : 0;
    return this.isLast ? 1 : Math.min(1, this.elapsed / this.slide.seconds);
  }

  // #endregion

  // #region Actions - Input

  public onkeydown = (event: KeyboardEvent): void => {
    if (event.altKey || event.ctrlKey || event.metaKey) return;
    const onControl = event.target instanceof HTMLElement && event.target.closest("button, a") !== null;
    const turn: Record<string, (() => void) | undefined> = {
      ArrowRight: this.next,
      ArrowLeft: this.previous,
      Escape: this.close,
      Home: () => this.show(0),
      End: () => this.show(this.slides.length - 1),
      " ": onControl ? undefined : this.toggle,
    };
    const act = turn[event.key];
    if (!act) return;
    event.preventDefault();
    act();
  };

  /** Tap or click anywhere to go on, press to hold and let go to resume, swipe either way to turn, pull down to leave. */
  public gestures = (stage: HTMLElement): (() => void) => {
    let start: { x: number; y: number; at: number; id: number } | null = null;
    const down = (event: PointerEvent) => {
      if (event.button !== 0 || (event.target as Element).closest("button, a")) return;
      start = { x: event.clientX, y: event.clientY, at: performance.now(), id: event.pointerId };
      this.hold("press", true);
    };
    const up = (event: PointerEvent) => {
      if (!start || event.pointerId !== start.id) return;
      const [x, y, held] = [event.clientX - start.x, event.clientY - start.y, performance.now() - start.at];
      cancel();
      if (y > PULL_DOWN_PX && y > Math.abs(x) * 1.5) this.close();
      else if (Math.abs(x) > SWIPE_PX && Math.abs(x) > Math.abs(y)) (x < 0 ? this.next : this.previous)();
      else if (held < TAP_MS && Math.hypot(x, y) < 12) this.next();
    };
    const cancel = () => {
      start = null;
      this.hold("press", false);
    };
    // A long press must not open the browser's own menu, which would end the hold.
    const menu = (event: Event) => {
      if (start) event.preventDefault();
    };
    stage.addEventListener("pointerdown", down);
    stage.addEventListener("contextmenu", menu);
    window.addEventListener("pointerup", up);
    window.addEventListener("pointercancel", cancel);
    return () => {
      stage.removeEventListener("pointerdown", down);
      stage.removeEventListener("contextmenu", menu);
      window.removeEventListener("pointerup", up);
      window.removeEventListener("pointercancel", cancel);
    };
  };

  // #endregion
}
