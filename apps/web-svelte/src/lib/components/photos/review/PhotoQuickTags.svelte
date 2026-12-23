<script lang="ts">
  import { Plus, Repeat2 } from "@lucide/svelte";
  import { Button, ToggleButton } from "@prismedia/ui-svelte";
  import { QUICK_TAG_LIMIT } from "$lib/photos/photo-review.svelte";

  /** Tags that go on or off with one press: the most used ones first, then any others the photo has. */
  interface Props {
    disabled: boolean;
    /** The photo's tags. */
    names: string[];
    onMore: () => void;
    /** Adds the tags of the photo before. Left out when there are none to add. */
    onRepeat?: () => void;
    onToggle: (name: string) => void;
    quick: string[];
  }

  let { disabled, names, onMore, onRepeat, onToggle, quick }: Props = $props();

  const others = $derived(names.filter((name) => !quick.includes(name)));
</script>

<div class="quick-tags" role="group" aria-label="Tags">
  {#each [...quick, ...others] as name, index (name)}
    <ToggleButton
      size="sm"
      class="quick-tag"
      {disabled}
      bind:pressed={() => names.includes(name), () => onToggle(name)}
    >
      {#if index < Math.min(quick.length, QUICK_TAG_LIMIT)}<kbd>{index + 1}</kbd>{/if}
      <span class="quick-name">{name}</span>
    </ToggleButton>
  {/each}
  {#if onRepeat}
    <Button variant="ghost" size="sm" class="quick-tag" {disabled} onclick={onRepeat}><kbd>0</kbd><Repeat2 class="size-4" />Same as last</Button>
  {/if}
  <Button variant="ghost" size="sm" class="quick-tag" {disabled} onclick={onMore}><Plus class="size-4" />Other tags</Button>
</div>

<style>
  .quick-tags {
    display: flex;
    flex-direction: column;
    gap: 2px;
  }

  .quick-tags :global(.quick-tag) {
    flex: none;
    justify-content: flex-start;
    gap: 0.6rem;
    height: 2.3rem;
    padding-inline: 0.45rem;
    font-weight: 400;
  }

  .quick-name {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  @container (max-width: 1020px) {
    .quick-tags {
      flex-direction: row;
      gap: 0.35rem;
      margin-inline: calc(-1 * var(--spacing-gutter));
      padding-inline: 1.25rem;
      overflow: auto hidden;
      scrollbar-width: none;
    }

    .quick-tags :global(.quick-tag) {
      height: 2.2rem;
      border: 1px solid var(--color-border);
      padding-inline: 0.75rem;
    }
  }
</style>
