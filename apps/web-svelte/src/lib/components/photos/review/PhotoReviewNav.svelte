<script lang="ts">
  import { buttonVariants, cn } from "@prismedia/ui-svelte";
  import type { PhotoReviewCounts } from "$lib/api/photo-review";
  import { REVIEW_VIEWS, TRASH_VIEW, type ReviewView } from "$lib/photos/review-lists";

  /** The review lists and how much each holds. A column beside the photos, and a row above them on phones. */
  interface Props {
    counts: PhotoReviewCounts | null;
    trashCount: number;
    view: ReviewView;
  }

  let { counts, trashCount, view }: Props = $props();

  let nav = $state<HTMLElement | null>(null);

  // On phones the row can be longer than the screen. Only the row itself may move, never the page.
  $effect(() => {
    const current = nav?.querySelector<HTMLElement>(`[href$="=${view}"]`);
    if (nav && current) nav.scrollLeft = current.offsetLeft - nav.offsetLeft - (nav.clientWidth - current.offsetWidth) / 2;
  });

  function countOf(id: ReviewView): string {
    return (id === TRASH_VIEW ? trashCount : counts?.[id])?.toLocaleString() ?? "";
  }
</script>

<nav class="review-nav" aria-label="Review lists" bind:this={nav}>
  {#each REVIEW_VIEWS as { id, label, icon: Icon } (id)}
    <a
      href={`/photos/review?list=${id}`}
      class={cn(buttonVariants({ variant: view === id ? "secondary" : "ghost", size: "sm" }), "review-list")}
      class:is-trash={id === TRASH_VIEW}
      aria-current={view === id ? "page" : undefined}
      data-sveltekit-noscroll
    >
      <Icon class="size-4" />
      <span class="review-label">{label}</span>
      <span class="review-count">{countOf(id)}</span>
    </a>
  {/each}
</nav>

<style>
  .review-nav {
    display: flex;
    flex: 0 0 13.5rem;
    flex-direction: column;
    gap: 2px;
    padding: 0.5rem;
    border: 1px solid var(--color-border-subtle);
    border-radius: var(--radius-md);
    background: var(--color-surface-1);
  }

  .review-nav :global(.review-list) {
    flex: none;
    justify-content: flex-start;
    gap: 0.65rem;
    height: 2.5rem;
    padding-inline: 0.6rem;
    font-weight: 400;
  }

  .review-nav :global(.review-list svg) {
    flex: none;
    opacity: 0.65;
  }

  .review-nav :global(.review-list[aria-current] svg) {
    color: var(--entity-accent);
    opacity: 1;
  }

  .review-nav :global(.review-list.is-trash) {
    margin-top: 0.85rem;
    overflow: visible;
  }

  .review-nav :global(.review-list.is-trash)::before {
    position: absolute;
    inset: -0.45rem 0.4rem auto;
    border-top: 1px solid var(--color-border-subtle);
    content: "";
  }

  .review-nav :global(.review-list) {
    position: relative;
  }

  .review-label {
    flex: 1;
  }

  .review-count {
    color: var(--color-text-muted);
    font-variant-numeric: tabular-nums;
    font-size: var(--text-caption);
  }

  @container (max-width: 720px) {
    .review-nav {
      flex: none;
      flex-direction: row;
      gap: 0.35rem;
      margin-inline: calc(-1 * var(--spacing-gutter));
      padding: 0 1.25rem;
      border: 0;
      background: none;
      overflow: auto hidden;
      scrollbar-width: none;
    }

    .review-nav :global(.review-list) {
      gap: 0.45rem;
      height: 2.2rem;
      border-color: var(--color-border);
      padding-inline: 0.7rem;
    }

    .review-nav :global(.review-list svg) {
      display: none;
    }

    .review-nav :global(.review-list.is-trash) {
      margin-top: 0;
    }

    .review-nav :global(.review-list.is-trash)::before {
      content: none;
    }
  }
</style>
