<script lang="ts">
  import { onDestroy, onMount } from "svelte";
  import { Check, Layers, Maximize2, Sparkles, Trash2, Undo2 } from "@lucide/svelte";
  import { Alert, Badge, Button, ToggleButton } from "@prismedia/ui-svelte";
  import type { PhotoGroupMember } from "$lib/api/photo-review";
  import { PHOTO_REVIEW_LIST, type PhotoReviewListCode } from "$lib/api/generated/codes";
  import EntityLightbox from "$lib/components/EntityLightbox.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
  import { copyFacts, describeShots, shotFacts } from "$lib/photos/photo-groups";
  import { PhotoGroupReview, type ReviewGroup } from "$lib/photos/photo-review.svelte";
  import type { PhotoTrash } from "$lib/photos/photo-trash.svelte";
  import { formatBytes } from "$lib/utils/format";
  import PhotoCover from "../PhotoCover.svelte";

  /** Compares copies or repeated shots and picks the ones to keep. */
  interface Props {
    hideNsfw: boolean;
    list: PhotoReviewListCode;
    /** Reports that a decision may have changed what the lists hold. */
    onChanged: () => void;
    trash: PhotoTrash;
  }

  let { hideNsfw, list, onChanged, trash }: Props = $props();

  const TILE = { width: 300, height: 200 };

  // The page builds a new list for every change of these.
  // svelte-ignore state_referenced_locally
  const review = new PhotoGroupReview(list, trash, hideNsfw);

  let viewer = $state.raw<{ members: PhotoGroupMember[]; index: number } | null>(null);
  let busy = $state(false);

  const copies = $derived(list === PHOTO_REVIEW_LIST.duplicates);
  const freed = $derived(review.rejected.reduce((sum, member) => sum + member.sizeBytes, 0));
  const decided = $derived(review.groups.filter((group) => group.rejected.length > 0));

  onMount(() => void review.load());
  onDestroy(() => review.dispose());

  async function run(change: () => Promise<void>) {
    busy = true;
    await change();
    busy = false;
    onChanged();
  }

  const titleOf = (group: ReviewGroup) => copies ? `Same photo, ${group.members.length} files` : describeShots(group.members);
  const settleLabel = (group: ReviewGroup) =>
    group.rejected.length === group.members.length ? "Trash all" : `Trash ${group.rejected.length}`;
</script>

<div class="groups">
  {#if review.loaded && (review.total > 0 || review.canUndo)}
    <div class="groups-status">
      <span class="groups-summary">
        {#if review.rejected.length > 0}
          <b>{review.rejected.length.toLocaleString()}</b> to trash, <b>{formatBytes(freed)}</b>
        {:else if review.total > 0}
          <b>{review.total.toLocaleString()}</b> {review.total === 1 ? "group" : "groups"}
        {/if}
      </span>
      <Button variant="ghost" size="sm" disabled={!review.canUndo || busy} onclick={() => run(() => review.undo())}><Undo2 class="size-4" />Undo</Button>
      {#if review.groups.length > 0}
        {#if decided.length > 0}
          <Button size="sm" disabled={busy} onclick={() => run(() => review.settle(decided))}><Trash2 class="size-4" />Trash {review.rejected.length.toLocaleString()}</Button>
        {/if}
        <Button variant="outline" size="sm" disabled={busy} onclick={() => review.keepBestInAll()}>
          <Sparkles class="size-4" />{review.groups.length < review.total ? `Keep best in these ${review.groups.length}` : "Keep best in all"}
        </Button>
      {/if}
    </div>
  {/if}

  {#if review.error}
    <Alert.Root variant="destructive" class="flex flex-wrap items-center justify-between gap-4 p-3">
      <Alert.Description>{review.error}</Alert.Description>
      {#if review.groups.length === 0}<Button variant="outline" size="sm" onclick={() => void review.load()}>Retry</Button>{/if}
    </Alert.Root>
  {/if}

  {#each review.groups as group (group.key)}
    <section class="group">
      <header>
        <h2>{titleOf(group)}</h2>
        <Button variant="ghost" size="sm" disabled={busy} onclick={() => run(() => review.keepAll(group))}>Keep all</Button>
        {#if group.rejected.length > 0}
          <Button variant="secondary" size="sm" disabled={busy} onclick={() => run(() => review.settle([group]))}><Trash2 class="size-4" />{settleLabel(group)}</Button>
        {:else}
          <Button variant="secondary" size="sm" disabled={busy} onclick={() => review.keepBest(group)}>Keep best</Button>
        {/if}
      </header>
      <div class="members">
        {#each group.members as member, index (member.photo.id)}
          {@const kept = !group.rejected.includes(member.photo.id)}
          <article>
            <div class="member-photo" class:is-rejected={!kept}>
              <ToggleButton
                class="member-toggle"
                aria-label={`Keep ${member.photo.title}`}
                bind:pressed={() => kept, () => review.toggle(group, member.photo.id)}
              >
                <PhotoCover label="" photo={member.photo} {...TILE} />
              </ToggleButton>
              {#if index === 0}<Badge variant="secondary" class="member-best">Best</Badge>{/if}
              <span class="member-state" aria-hidden="true">{#if kept}<Check class="size-3.5" />Keep{:else}<Trash2 class="size-3.5" />Trash{/if}</span>
              <Button variant="secondary" size="icon-sm" class="member-open" aria-label={`Open ${member.photo.title}`} onclick={() => (viewer = { members: group.members, index })}>
                <Maximize2 class="size-4" />
              </Button>
            </div>
            <dl>
              {#each copies ? copyFacts(member, group.members) : shotFacts(member, group.members) as fact (fact.label)}
                <div><dt>{fact.label}</dt><dd class:is-best={fact.best} title={fact.value}>{fact.value}</dd></div>
              {/each}
            </dl>
          </article>
        {/each}
      </div>
    </section>
  {:else}
    {#if !review.loaded}
      <StatePlaceholder icon={Layers} title="Comparing photos" busy />
    {:else if !review.error}
      <StatePlaceholder icon={Check} title={copies ? "No duplicates" : "No similar photos"} />
    {/if}
  {/each}
</div>

{#if viewer}
  <EntityLightbox
    cards={viewer.members.map((member) => entityCardToThumbnailCard(member.photo))}
    initialIndex={viewer.index}
    onClose={() => (viewer = null)}
  />
{/if}

<style>
  .groups {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    gap: 0.9rem;
  }

  .groups-status,
  header {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.5rem;
  }

  .groups-summary {
    flex: 1;
    color: var(--color-text-secondary);
    font-size: 0.9rem;
    white-space: nowrap;
  }

  .groups-summary b {
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.85rem;
    font-weight: 500;
  }

  .group {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    gap: 0.75rem;
    padding: 0.9rem;
    border: 1px solid var(--color-border-subtle);
    border-radius: var(--radius-lg, 12px);
    background: var(--color-surface-1);
  }

  h2 {
    flex: 1 0 auto;
    margin: 0;
    font-family: var(--font-heading, Geist, sans-serif);
    font-size: 1rem;
    font-weight: 600;
  }

  .members {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(min(16rem, 100%), 1fr));
    gap: 0.9rem;
  }

  article {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    align-content: start;
    gap: 0.5rem;
    min-width: 0;
  }

  .member-photo {
    position: relative;
    isolation: isolate;
  }

  .member-photo :global(.member-toggle) {
    display: block;
    width: 100%;
    height: auto;
    padding: 0;
    border-radius: var(--radius-sm, 6px);
    background: none;
  }

  .member-photo:not(.is-rejected) :global(.member-toggle) {
    box-shadow: 0 0 0 2px var(--color-text-primary);
  }

  .is-rejected :global(.member-toggle) {
    opacity: 0.4;
  }

  .member-photo :global(.member-best),
  .member-photo :global(.member-open),
  .member-state {
    position: absolute;
    /* Above the thumbnail's own layers. */
    z-index: 3;
  }

  .member-photo :global(.member-best) {
    top: 0.5rem;
    left: 0.5rem;
    pointer-events: none;
  }

  .member-photo :global(.member-open) {
    top: 0.5rem;
    right: 0.5rem;
  }

  .member-state {
    right: 0.5rem;
    bottom: 0.5rem;
    display: flex;
    align-items: center;
    gap: 0.35rem;
    height: 1.75rem;
    padding-inline: 0.65rem;
    border-radius: var(--radius-sm, 6px);
    background: var(--color-primary);
    color: var(--color-primary-foreground);
    font-size: 0.82rem;
    font-weight: 500;
    pointer-events: none;
  }

  .is-rejected .member-state {
    background: #351014;
    color: #ff9ba0;
  }

  dl {
    margin: 0;
  }

  dl div {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.75rem;
    min-height: 1.6rem;
    font-size: 0.82rem;
  }

  dt {
    color: var(--color-text-muted);
  }

  dd {
    overflow: hidden;
    min-width: 0;
    margin: 0;
    color: var(--color-text-muted);
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.78rem;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .is-best {
    color: var(--color-text-primary);
    font-weight: 600;
  }

  @container (max-width: 720px) {
    .group {
      padding: 0.75rem;
    }

    h2 {
      flex-basis: 100%;
    }

    .members {
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: 0.9rem 0.65rem;
    }
  }
</style>
