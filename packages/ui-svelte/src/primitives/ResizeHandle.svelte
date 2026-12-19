<!--
  A draggable edge that resizes a neighbouring pane. It is a focusable separator, so arrow keys,
  Home and End resize it too, and a double click restores the default size.
-->
<script lang="ts">
  import { cn } from "../lib/utils";

  interface Props {
    /** Current size in pixels. */
    value: number;
    min: number;
    max: number;
    /** Size restored by a double click or the Enter key. */
    defaultValue?: number;
    /** Which edge of the pane the handle sits on; dragging away from the pane grows it. */
    edge?: "left" | "right";
    /** Accessible name, for example "Resize assistant panel". */
    label: string;
    /** Pixels per arrow key press. */
    step?: number;
    class?: string;
    onresize: (value: number) => void;
  }

  let { value, min, max, defaultValue, edge = "left", label, step = 24, class: className, onresize }: Props = $props();

  let dragging = $state(false);
  let startX = 0;
  let startValue = 0;

  const clamp = (next: number) => Math.round(Math.min(max, Math.max(min, next)));

  function pointerdown(event: PointerEvent) {
    if (event.button !== 0) return;
    dragging = true;
    startX = event.clientX;
    startValue = value;
    (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
    event.preventDefault();
  }

  function pointermove(event: PointerEvent) {
    if (!dragging) return;
    const delta = event.clientX - startX;
    onresize(clamp(startValue + (edge === "left" ? -delta : delta)));
  }

  function keydown(event: KeyboardEvent) {
    const grow = edge === "left" ? "ArrowLeft" : "ArrowRight";
    const shrink = edge === "left" ? "ArrowRight" : "ArrowLeft";
    let next: number | null = null;
    if (event.key === grow) next = value + step;
    else if (event.key === shrink) next = value - step;
    else if (event.key === "Home") next = min;
    else if (event.key === "End") next = max;
    else if (event.key === "Enter" && defaultValue !== undefined) next = defaultValue;
    if (next === null) return;
    event.preventDefault();
    onresize(clamp(next));
  }
</script>

<!-- A focusable separator is an interactive ARIA widget (window splitter pattern). -->
<!-- svelte-ignore a11y_no_noninteractive_tabindex, a11y_no_noninteractive_element_interactions -->
<div
  role="separator"
  aria-orientation="vertical"
  aria-label={label}
  aria-valuenow={value}
  aria-valuemin={min}
  aria-valuemax={max}
  tabindex="0"
  class={cn(
    "group absolute top-0 bottom-0 z-10 flex w-3 cursor-col-resize touch-none justify-center outline-none",
    edge === "left" ? "-left-1.5" : "-right-1.5",
    className,
  )}
  onpointerdown={pointerdown}
  onpointermove={pointermove}
  onpointerup={() => (dragging = false)}
  onpointercancel={() => (dragging = false)}
  ondblclick={() => defaultValue !== undefined && onresize(clamp(defaultValue))}
  onkeydown={keydown}
>
  <span
    class={cn(
      "h-full w-px bg-transparent transition-colors duration-fast group-hover:bg-border-default group-focus-visible:bg-border-accent-strong",
      dragging && "bg-border-accent-strong",
    )}
  ></span>
</div>
