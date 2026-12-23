<script lang="ts">
  import { Check, Tag, TagsIcon } from "@lucide/svelte";
  import { Button, SearchInput } from "@prismedia/ui-svelte";
  import type { PhotoTag } from "$lib/api/photos";

  /** Tags to pick from. A column where there is room beside the photos, and a row above them otherwise. */
  interface Props {
    chosen: string[];
    onToggle: (id: string) => void;
    onToggleUntagged: () => void;
    query: string;
    tags: PhotoTag[];
    untagged: boolean;
    untaggedCount: number;
  }

  let {
    chosen,
    onToggle,
    onToggleUntagged,
    query = $bindable(),
    tags,
    untagged,
    untaggedCount,
  }: Props = $props();
</script>

<aside class="tag-list" aria-label="Tags">
  <SearchInput bind:value={query} ariaLabel="Find a tag" placeholder="Find a tag…" onClear={() => (query = "")} />
  <div class="tag-rows">
    {#if untaggedCount > 0 || untagged}
      <Button variant={untagged ? "secondary" : "ghost"} size="sm" class="tag-row" aria-pressed={untagged} onclick={onToggleUntagged}>
        <TagsIcon class="size-3.5" />
        <span class="tag-name">Untagged</span>
        <span class="tag-count">{untaggedCount.toLocaleString()}</span>
      </Button>
    {/if}
    {#each tags as tag (tag.id)}
      {@const active = chosen.includes(tag.id)}
      <Button variant={active ? "secondary" : "ghost"} size="sm" class="tag-row" aria-pressed={active} onclick={() => onToggle(tag.id)}>
        {#if active}<Check class="size-3.5" />{:else}<Tag class="size-3.5" />{/if}
        <span class="tag-name">{tag.name}</span>
        <span class="tag-count">{tag.count.toLocaleString()}</span>
      </Button>
    {/each}
  </div>
</aside>

<style>
  .tag-list {
    display: flex;
    flex-direction: column;
    gap: 0.5rem;
    max-height: calc(100dvh - var(--photo-page-top) - 1rem);
    padding: 0.6rem;
    border: 1px solid var(--color-border-subtle);
    border-radius: var(--radius-md);
    background: var(--color-surface-1);
  }

  .tag-rows {
    display: flex;
    flex-direction: column;
    gap: 1px;
    min-height: 0;
    overflow-y: auto;
    scrollbar-width: thin;
  }

  .tag-rows :global(.tag-row) {
    flex: none;
    justify-content: flex-start;
    gap: 0.55rem;
    padding-inline: 0.5rem;
    font-weight: 400;
  }

  .tag-rows :global(.tag-row svg) {
    flex: none;
    opacity: 0.6;
  }

  .tag-rows :global(.tag-row[aria-pressed="true"] svg) {
    opacity: 1;
  }

  .tag-name {
    flex: 1;
    overflow: hidden;
    text-align: left;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .tag-count {
    color: var(--color-text-muted);
    font-variant-numeric: tabular-nums;
    font-size: var(--text-caption);
  }

  @container (max-width: 720px) {
    .tag-list {
      max-height: none;
      padding: 0;
      border: 0;
      background: none;
    }

    .tag-rows {
      flex-direction: row;
      gap: 0.35rem;
      margin-inline: calc(-1 * var(--spacing-gutter));
      padding-inline: 1.25rem;
      overflow: auto hidden;
      scrollbar-width: none;
    }

    .tag-rows :global(.tag-row) {
      border-color: var(--color-border);
      padding-inline: 0.65rem;
    }

    .tag-rows :global(.tag-row svg) {
      display: none;
    }

    .tag-name {
      max-width: 12rem;
    }
  }
</style>
