<script lang="ts">
  import { getContext, onMount } from "svelte";
  import { prefersReducedMotion } from "@prismedia/ui-svelte";

  /** Counts up to a number once its sheet has landed. Assistive technology only ever hears the number itself. */
  let { value }: { value: number } = $props();

  const DELAY = 420;
  const LENGTH = 1100;
  const still = getContext<boolean>("review-still") || prefersReducedMotion();
  let shown = $state(still ? null : 0);

  onMount(() => {
    if (still) return;
    const start = performance.now() + DELAY;
    let frame = requestAnimationFrame(function count(now) {
      const told = Math.min(1, Math.max(0, (now - start) / LENGTH));
      shown = told < 1 ? Math.round(value * (1 - (1 - told) ** 4)) : null;
      if (told < 1) frame = requestAnimationFrame(count);
    });
    return () => cancelAnimationFrame(frame);
  });
</script>

<span class="count"><span class="sr-only">{value.toLocaleString()}</span><span aria-hidden="true">{(shown ?? value).toLocaleString()}</span></span>
