<script lang="ts">
  import { Badge, Button, buttonVariants, cn } from "@prismedia/ui-svelte";
  import { ChevronDown } from "@lucide/svelte";
  import { aspectRatioForKind, toAspectRatioNumeric } from "$lib/entities/entity-thumbnail";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import type { SearchResultGroup } from "$lib/search/models";
  import { SEARCH_KIND_CONFIG } from "./search-kind-config";
  import SearchResultCard from "./SearchResultCard.svelte";

  let { group, currentPath, topResultId, incomplete, remaining, onExpand, selected, onSelectedChange }: {
    incomplete: boolean; group: SearchResultGroup; currentPath: string; topResultId?: string;
    remaining: number; onExpand: () => void;
    selected: ReadonlySet<string>; onSelectedChange?: (id: string, value: boolean) => void;
  } = $props();
  const config = $derived(SEARCH_KIND_CONFIG[group.kind]);
  const Icon = $derived(config.icon);
  const aspectRatio = $derived(toAspectRatioNumeric(aspectRatioForKind(group.kind)));
  const wide = $derived(aspectRatio > 1);
  const compact = $derived(group.items.length <= 2);
  const titleId = $props.id();
</script>

<section aria-labelledby={titleId} class="flex min-w-0 flex-col gap-3" class:full={!compact}
  style:--thumbnail-row-ratio={compact ? aspectRatio : undefined}>
  <header class="flex items-center justify-between gap-3">
    <h2 id={titleId} class="flex items-center gap-2 font-heading text-xl font-semibold tracking-tight">
      <Icon class="size-5" color={entityAccentForKind(group.kind).primary} aria-hidden="true" />
      {config.label} <Badge variant="secondary">{group.total}{incomplete ? "+" : ""}</Badge>
    </h2>
    <a href={config.href} class={buttonVariants({ variant: "ghost", size: "sm" })} aria-label={`Browse all ${config.label.toLowerCase()}`}>Browse all</a>
  </header>
  <div class={cn("grid items-start gap-3", compact ? "grid-cols-1" : wide ? "grid-cols-[repeat(auto-fill,minmax(min(100%,17rem),1fr))]" : "grid-cols-2 sm:grid-cols-[repeat(auto-fill,minmax(10rem,1fr))]")}>
    {#each group.items as item (item.id)}
      <SearchResultCard row={compact} {item} {currentPath} highlighted={!onSelectedChange && item.id === topResultId}
        selected={selected.has(item.id)}
        onSelectedChange={onSelectedChange ? value => onSelectedChange?.(item.id, value) : undefined} />
    {/each}
  </div>
  {#if remaining > 0}
    <div class="flex justify-center">
      <Button variant="outline" onclick={onExpand}>
        <ChevronDown data-icon="inline-start" /> Show more ({remaining} remaining)
      </Button>
    </div>
  {/if}
</section>

<style>
  section:not(.full) {
    --thumbnail-title-size: clamp(1rem, 1.2vw, 1.2rem);
    --thumbnail-subtitle-size: .875rem;
    --thumbnail-row-height: clamp(6rem, 9vw, 8rem);
    --thumbnail-row-width: min(39%, calc(var(--thumbnail-row-height) * var(--thumbnail-row-ratio)));
  }
  .full { grid-column: 1 / -1; }
</style>
