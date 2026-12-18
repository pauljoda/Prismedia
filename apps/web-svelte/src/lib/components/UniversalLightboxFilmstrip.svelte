<script lang="ts">
  import { ChevronLeft, ChevronRight } from "@lucide/svelte";
  import { Button, cn } from "@prismedia/ui-svelte";
  import { getThumbnailUrl } from "$lib/api/capabilities";
  import NsfwBlur from "./nsfw/NsfwBlur.svelte";
  import type { UniversalLightboxEntity } from "./universal-lightbox-media";

  interface Props {
    entities: UniversalLightboxEntity[];
    index: number;
    loop: boolean;
    counterStart: number;
    goPrev: () => void;
    goNext: () => void;
    onSelect: (id: string) => void;
  }

  let { entities, index, loop, counterStart, goPrev, goNext, onSelect }: Props = $props();
  let stripThumbEls: Array<HTMLButtonElement | undefined> = $state([]);

  $effect(() => {
    const el = stripThumbEls[index];
    if (!el?.scrollIntoView) return;
    if (el.parentElement?.contains(document.activeElement)) el.focus({ preventScroll: true });
    el.scrollIntoView({ inline: "center", block: "nearest", behavior: "auto" });
  });
</script>

<div class="filmstrip" role="group" aria-label="Browse images">
  <Button variant="ghost" size="detail-icon" onclick={goPrev} disabled={!loop && index === 0}
    aria-label="Previous" title="Previous (←)">
    <ChevronLeft />
  </Button>
  <div class="thumb-strip">
    {#each entities as item, i (item.id)}
      <Button variant="ghost" size="detail-icon"
        onclick={() => onSelect(item.id)}
        bind:ref={() => stripThumbEls[i] ?? null, next => stripThumbEls[i] = next ?? undefined}
        class={cn("thumbnail overflow-hidden p-0 opacity-60 hover:opacity-100", i === index && "opacity-100")}
        aria-label={`Image ${counterStart + i + 1}`}
        aria-current={i === index ? "true" : undefined}
        tabindex={i === index ? 0 : -1}
        title={item.title}
      >
        <NsfwBlur isNsfw={item.isNsfw === true} class="size-full">
          {@const thumbnail = getThumbnailUrl(item.capabilities) ?? item.coverUrl}
          {#if thumbnail}
            <img src={thumbnail} alt="" loading="lazy" class="size-full object-cover" />
          {:else}
            {counterStart + i + 1}
          {/if}
        </NsfwBlur>
      </Button>
    {/each}
  </div>
  <Button variant="ghost" size="detail-icon" onclick={goNext} disabled={!loop && index === entities.length - 1}
    aria-label="Next" title="Next (→)">
    <ChevronRight />
  </Button>
</div>

<style>
  .filmstrip {
    display: flex;
    align-items: center;
    justify-content: center;
    gap: var(--spacing-control-gap-sm);
    padding: var(--spacing-control-gap-sm) var(--spacing-control-gap) calc(var(--spacing-control-gap-sm) + env(safe-area-inset-bottom, 0px));
    border-top: 1px solid var(--color-border-subtle);
    background: var(--color-surface-1);
  }

  .thumb-strip {
    display: flex;
    min-width: 0;
    gap: var(--spacing-control-gap);
    padding: var(--spacing-control-gap-sm);
    overflow-x: auto;
    scrollbar-width: thin;
    overscroll-behavior-x: contain;
    scroll-behavior: smooth;
  }

  .thumb-strip :global(.thumbnail[aria-current]) {
    outline: 2px solid var(--color-text-primary);
    outline-offset: 2px;
  }

  @media (prefers-reduced-motion: reduce) {
    .thumb-strip { scroll-behavior: auto; }
  }
</style>
