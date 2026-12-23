<script lang="ts">
  import { page } from "$app/state";
  import { afterNavigate, goto } from "$app/navigation";
  import { Button } from "@prismedia/ui-svelte";
  import PrismediaLoadingMark from "$lib/components/PrismediaLoadingMark.svelte";
  import ReviewStory from "$lib/components/review/ReviewStory.svelte";
  import { fetchActivityReview } from "$lib/api/activity-review";
  import { fetchEntityThumbnails } from "$lib/api/entities";
  import { resolveEntityHref } from "$lib/entities/entity-codes";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { Review } from "$lib/review/review";
  import { readReviewWindow } from "$lib/review/review-window";

  const nsfw = useNsfw();
  let review = $state.raw<Review | null>(null);
  let problem = $state<string | null>(null);
  let cameFromApp = false;

  afterNavigate(({ from }) => (cameFromApp = from !== null));

  $effect(() => {
    const window = readReviewWindow(page.url.searchParams);
    const hideNsfw = nsfw.mode === "off";
    const controller = new AbortController();
    review = problem = null;
    if (!window) {
      problem = "This address does not name a period to review.";
      return;
    }
    load(window, hideNsfw, controller.signal).then(
      (made) => (review = made),
      (error) => {
        if (!controller.signal.aborted) problem = error instanceof Error ? error.message : "This review could not be made.";
      },
    );
    return () => controller.abort();
  });

  async function load(window: NonNullable<ReturnType<typeof readReviewWindow>>, hideNsfw: boolean, signal: AbortSignal): Promise<Review> {
    const response = await fetchActivityReview(window, hideNsfw, signal);
    // Without the library's own thumbnails the review still has the cover paths it was sent with.
    const thumbnails = await fetchEntityThumbnails(response.titles.map((title) => title.id), { hideNsfw, signal }).catch(() => []);
    return new Review(response, new Map(thumbnails.map((entity) => [entity.id, entityCardToThumbnailCard(entity, resolveEntityHref(entity.kind, entity.id))])));
  }

  function close() {
    if (cameFromApp) history.back();
    else void goto("/stats");
  }
</script>

<svelte:head>
  <title>{review ? `${review.label} · ` : ""}Review · Prismedia</title>
</svelte:head>

{#if review && review.cards.length > 0}
  {#key review}<ReviewStory {review} onclose={close} />{/key}
{:else}
  <section class="grid min-h-[60vh] place-content-center justify-items-center gap-3 px-4 text-center">
    {#if problem || review}
      <h1 class="font-heading text-xl font-semibold text-text-primary" role={problem ? "alert" : undefined}>
        {problem ?? `Nothing to review for ${review?.label}`}
      </h1>
      <Button variant="secondary" onclick={close}>Back to stats</Button>
    {:else}
      <PrismediaLoadingMark />
    {/if}
  </section>
{/if}
