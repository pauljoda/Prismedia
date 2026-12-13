<script lang="ts">
  import { onDestroy } from "svelte";
  import { page } from "$app/state";
  import { ShieldAlert } from "@lucide/svelte";
  import { fetchPhotoReviewCounts, type PhotoReviewCounts } from "$lib/api/photo-review";
  import { PHOTO_REVIEW_LIST, type PhotoReviewListCode } from "$lib/api/generated/codes";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { photoTrashOf } from "$lib/photos/photo-trash.svelte";
  import { isGroupedList, reviewViewFrom, TRASH_VIEW } from "$lib/photos/review-lists";
  import { useSession } from "$lib/stores/session.svelte";
  import PhotoPageHeader from "../PhotoPageHeader.svelte";
  import PhotoGroupList from "./PhotoGroupList.svelte";
  import PhotoReviewDeck from "./PhotoReviewDeck.svelte";
  import PhotoReviewNav from "./PhotoReviewNav.svelte";
  import PhotoTrashView from "./PhotoTrashView.svelte";

  const nsfw = useNsfw();
  const session = useSession();
  const accent = entityAccentForKind(ENTITY_KIND.image);

  /** Decisions come quickly; the lists are counted again once they pause. */
  const RECOUNT_DELAY_MS = 1500;

  let counts = $state.raw<PhotoReviewCounts | null>(null);
  let recountTimer: ReturnType<typeof setTimeout> | undefined;
  let counting: AbortController | null = null;

  const view = $derived(reviewViewFrom(page.url.searchParams.get("list")));
  const hideNsfw = $derived(nsfw.mode === "off");
  const trash = $derived(photoTrashOf(session.user?.id ?? ""));

  $effect(() => {
    void view;
    void hideNsfw;
    if (session.isAdmin) recount(0);
  });

  onDestroy(() => {
    clearTimeout(recountTimer);
    counting?.abort();
  });

  function recount(delay = RECOUNT_DELAY_MS) {
    clearTimeout(recountTimer);
    recountTimer = setTimeout(() => {
      counting?.abort();
      const abort = (counting = new AbortController());
      fetchPhotoReviewCounts({ hideNsfw, excludedPhotoIds: trash.ids }, { signal: abort.signal })
        .then((loaded) => (counts = loaded))
        .catch(() => {
          // The list itself reports problems; old numbers are better than none.
        });
    }, delay);
  }
</script>

<svelte:head><title>Review photos · Prismedia</title></svelte:head>

<section class="review" style:--entity-accent={accent.primary} style:--entity-accent-secondary={accent.secondary}>
  <PhotoPageHeader newPhotos={counts?.[PHOTO_REVIEW_LIST.new] ?? null} />
  {#if !session.isAdmin}
    <StatePlaceholder icon={ShieldAlert} title="Only administrators can review photos" />
  {:else}
    <div class="review-body">
      <PhotoReviewNav {view} {counts} trashCount={trash.ids.length} />
      <div class="review-main">
        {#key `${view}:${hideNsfw}`}
          {#if view === TRASH_VIEW}
            <PhotoTrashView {trash} {hideNsfw} onChanged={() => recount()} />
          {:else if isGroupedList(view)}
            <PhotoGroupList list={view as PhotoReviewListCode} {trash} {hideNsfw} onChanged={() => recount()} />
          {:else}
            <PhotoReviewDeck list={view as PhotoReviewListCode} {trash} {hideNsfw} onChanged={() => recount()} />
          {/if}
        {/key}
      </div>
    </div>
  {/if}
</section>

<style>
  .review {
    container-type: inline-size;
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    gap: 0.9rem;
  }

  .review-body {
    display: flex;
    align-items: flex-start;
    gap: 1.1rem;
  }

  .review-main {
    flex: 1 1 0;
    min-width: 0;
  }

  @container (max-width: 720px) {
    .review-body {
      flex-direction: column;
      align-items: stretch;
      gap: 0.8rem;
    }

    .review-main {
      flex: none;
    }
  }
</style>
