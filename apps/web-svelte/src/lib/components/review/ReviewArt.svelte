<script lang="ts">
  import { PaperFan } from "@prismedia/ui-svelte";
  import type { ReviewTitle } from "$lib/review/review";

  /** A cover shown whole in its kind's own frame, or the title's paper fan when it has none. */
  interface Props {
    title: ReviewTitle;
    /** Shown larger than about 240 pixels wide. */
    large?: boolean;
    /** Portraits are round. */
    round?: boolean;
    class?: string;
  }

  let { title, large = false, round = false, class: className }: Props = $props();
  let missing = $state(false);
  const src = $derived(large ? title.large : title.small);
</script>

<span class={["art", className]} class:round style="{title.paper.style}--aspect:{round ? 1 : title.aspect}" aria-hidden="true">
  {#if src && !missing}
    <img {src} alt="" draggable="false" onerror={() => (missing = true)} />
  {:else}
    <PaperFan title={title.name} />
  {/if}
</span>

<style>
  .art {
    position: relative;
    display: block;
    overflow: hidden;
    aspect-ratio: var(--aspect);
    border-radius: var(--radius-md);
    background: var(--entity-deep);
    box-shadow: var(--shadow-elevated);
  }

  .round { border-radius: 50%; }

  img {
    width: 100%;
    height: 100%;
    object-fit: cover;
  }
</style>
