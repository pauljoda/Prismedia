import type { Attachment } from "svelte/attachments";
import { dur, ease, prefersReducedMotion } from "./transitions";

// #region Types

interface Place {
  left: number;
  top: number;
  width: number;
  height: number;
}

// #endregion

/**
 * Slides the raised sheet from the choice that was selected to the one that is now. The sheet is the
 * selected item's own `::before`, so nothing extra is rendered and the selection is right without
 * script. Items opt in with the `glide-item` class; the list attaches {@link SelectionGlide.attach}.
 */
export class SelectionGlide {
  // #region Static Variables

  private static readonly selected =
    '.glide-item:is([data-state="active"],[data-state="on"],[aria-current="page"],[aria-pressed="true"])';

  /** Attributes that can move the selection. */
  private static readonly watched = ["data-state", "aria-current", "aria-pressed"];

  // #endregion

  // #region Variables

  private readonly list: HTMLElement;
  private readonly observer: MutationObserver;
  private item: HTMLElement | null;
  private place: Place | null;

  // #endregion

  // #region Constructors

  private constructor(list: HTMLElement) {
    this.list = list;
    this.item = list.querySelector<HTMLElement>(SelectionGlide.selected);
    this.place = this.measure(this.item);
    this.observer = new MutationObserver(() => this.follow());
    this.observer.observe(list, { subtree: true, childList: true, attributeFilter: SelectionGlide.watched });
  }

  // #endregion

  // #region Actions - Following

  /** Makes a list's selection glide. Use as `{@attach SelectionGlide.attach}`. */
  public static readonly attach: Attachment<HTMLElement> = (list) => {
    if (typeof MutationObserver === "undefined") return;
    const glide = new SelectionGlide(list);
    return () => glide.observer.disconnect();
  };

  private follow(): void {
    const next = this.list.querySelector<HTMLElement>(SelectionGlide.selected);
    if (next === this.item) return;
    const from = this.place;
    const to = this.measure(next);
    this.item = next;
    this.place = to;
    if (!next?.animate || !from || !to || !to.width || prefersReducedMotion()) return;
    const inset = `${from.top - to.top}px ${to.left + to.width - from.left - from.width}px ${to.top + to.height - from.top - from.height}px ${from.left - to.left}px`;
    next.animate([{ inset }, { inset: "0px" }], {
      duration: dur.moderate,
      easing: ease.enter,
      pseudoElement: "::before",
    });
  }

  /** Where an item sits inside the list, so scrolling the page between selections doesn't matter. */
  private measure(item: HTMLElement | null): Place | null {
    if (!item) return null;
    const list = this.list.getBoundingClientRect();
    const { left, top, width, height } = item.getBoundingClientRect();
    return {
      left: left - list.left + this.list.scrollLeft,
      top: top - list.top + this.list.scrollTop,
      width,
      height,
    };
  }

  // #endregion
}
