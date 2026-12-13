import { findEntityGridScrollAncestor } from "$lib/components/entities/entity-grid-viewport.svelte";

/**
 * Follows which part of a tall element is on screen, whichever ancestor scrolls it. Offsets are measured from
 * the element's own top edge to the first pixel that fixed bars above it leave visible.
 */
export class PhotoScroll {
  /** First visible offset. Negative while content above the element is still on screen. */
  top = $state(0);
  /** Visible height below the fixed bars. */
  height = $state(0);

  private content: HTMLElement | null = null;
  private scroller: Element | null = null;

  /** @param inset Height of the bars that cover the top of the scrolling area. */
  constructor(private readonly inset: () => number) {}

  /** Attachment for the element to follow. */
  attach = (content: HTMLElement): (() => void) => {
    this.content = content;
    this.scroller = findEntityGridScrollAncestor(content);
    const target: EventTarget = this.scroller ?? window;
    let frame: number | null = null;
    const schedule = () => {
      frame ??= requestAnimationFrame(() => {
        frame = null;
        this.measure();
      });
    };
    const observer = new ResizeObserver(schedule);
    observer.observe(content);
    if (this.scroller) observer.observe(this.scroller);
    target.addEventListener("scroll", schedule, { passive: true });
    window.addEventListener("resize", schedule, { passive: true });
    this.measure();

    return () => {
      if (frame !== null) cancelAnimationFrame(frame);
      observer.disconnect();
      target.removeEventListener("scroll", schedule);
      window.removeEventListener("resize", schedule);
      this.content = null;
    };
  };

  /** Scrolls so an offset is the first one visible. */
  scrollTo(offset: number): void {
    if (!this.content) return;
    (this.scroller ?? window).scrollBy({ top: offset - this.currentTop(), behavior: "instant" });
    this.measure();
  }

  /** Scrolls to the very top of the page, above the element. */
  scrollToStart(): void {
    (this.scroller ?? window).scrollTo({ top: 0, behavior: "instant" });
    this.measure();
  }

  measure = (): void => {
    if (!this.content) return;
    this.top = this.currentTop();
    this.height = Math.max(0, (this.scroller?.clientHeight ?? window.innerHeight) - this.inset());
  };

  private currentTop(): number {
    const origin = this.scroller?.getBoundingClientRect().top ?? 0;
    return origin + this.inset() - (this.content?.getBoundingClientRect().top ?? 0);
  }
}
