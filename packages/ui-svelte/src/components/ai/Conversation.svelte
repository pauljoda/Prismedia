<!--
  Scrolling chat transcript. Follows new content while the reader is at the bottom and stops
  following once they scroll up, offering a jump back instead. Streaming text is not announced
  token by token: consumers pass each completed reply to `announcement` for one polite update.
-->
<script lang="ts">
  import type { Snippet } from "svelte";
  import { ArrowDown } from "@lucide/svelte";
  import { cn } from "../../lib/utils";
  import Button from "../../primitives/Button.svelte";

  interface Props {
    /** Accessible name of the transcript. */
    label: string;
    /** Latest completed reply, announced once to assistive technology. */
    announcement?: string;
    class?: string;
    /** Classes for the inner column that holds the messages, such as a reading width. */
    contentClass?: string;
    children: Snippet;
  }

  let { label, announcement = "", class: className, contentClass, children }: Props = $props();

  let viewport: HTMLDivElement | undefined = $state();
  let content: HTMLDivElement | undefined = $state();
  let following = $state(true);

  function atBottom(element: HTMLElement) {
    return element.scrollHeight - element.scrollTop - element.clientHeight < 48;
  }

  function scrollToEnd(behavior: ScrollBehavior = "auto") {
    if (!viewport) return;
    viewport.scrollTo({ top: viewport.scrollHeight, behavior });
  }

  $effect(() => {
    if (!content || !viewport) return;
    const observer = new ResizeObserver(() => {
      if (following) scrollToEnd();
    });
    observer.observe(content);
    return () => observer.disconnect();
  });
</script>

<div class={cn("relative flex min-h-0 flex-1 flex-col", className)}>
  <div
    bind:this={viewport}
    class="min-h-0 flex-1 overflow-y-auto overscroll-contain"
    role="log"
    aria-label={label}
    aria-live="off"
    onscroll={() => {
      if (viewport) following = atBottom(viewport);
    }}
  >
    <div bind:this={content} class={cn("flex flex-col gap-5 p-4", contentClass)}>
      {@render children()}
    </div>
  </div>
  {#if !following}
    <Button
      variant="outline"
      size="icon-sm"
      class="absolute bottom-3 left-1/2 -translate-x-1/2 bg-surface-3"
      aria-label="Jump to latest"
      onclick={() => {
        following = true;
        scrollToEnd("smooth");
      }}
    >
      <ArrowDown class="size-4" />
    </Button>
  {/if}
  <div class="sr-only" aria-live="polite" aria-atomic="true">{announcement}</div>
</div>
