<script lang="ts">
  import { page } from "$app/state";
  import { Camera } from "@lucide/svelte";
  import { fetchPhotosToReview } from "$lib/api/photo-review";
  import { ENTITY_KIND, PHOTO_REVIEW_LIST } from "$lib/api/generated/codes";
  import PageHeader from "$lib/components/PageHeader.svelte";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { photoTrashOf } from "$lib/photos/photo-trash.svelte";
  import { entityPaper } from "$lib/entities/entity-paper";
  import { SelectionGlide } from "@prismedia/ui-svelte";
  import { useSession } from "$lib/stores/session.svelte";

  interface Props {
    /** Photos nobody has sorted yet, or null while they are counted. Left out where the page does not count them itself. */
    newPhotos?: number | null;
    count?: number;
  }

  let { newPhotos, count }: Props = $props();

  const REVIEW = "/photos/review";
  const VIEWS = [
    { href: "/photos", label: "Timeline" },
    { href: "/photos/map", label: "Map" },
    { href: "/photos/tags", label: "Tags" },
    { href: "/photos/albums", label: "Albums" },
    { href: REVIEW, label: "Review" },
  ];
  /** Beyond this the badge would push the other views aside. */
  const MAX_BADGE = 999;

  const nsfw = useNsfw();
  const session = useSession();

  let counted = $state(0);

  // Deciding what stays in the library is for administrators.
  const views = $derived(VIEWS.filter(({ href }) => href !== REVIEW || session.isAdmin));
  const waiting = $derived(newPhotos === undefined ? counted : newPhotos ?? 0);
  // The Timeline's address begins every other one, so only the longest match is current.
  const current = $derived(views.findLast(({ href }) => `${page.url.pathname}/`.startsWith(`${href}/`))?.href);

  $effect(() => {
    if (newPhotos !== undefined || !session.isAdmin) return;
    const abort = new AbortController();
    const scope = { hideNsfw: nsfw.mode === "off", excludedPhotoIds: photoTrashOf(session.user?.id ?? "").ids };
    fetchPhotosToReview(PHOTO_REVIEW_LIST.new, scope, 1, { signal: abort.signal })
      .then(({ total }) => (counted = total))
      .catch(() => {
        // The badge is a hint; the page works without it.
      });
    return () => abort.abort();
  });
</script>

<div class="photo-header library-index" style={entityPaper(ENTITY_KIND.image).style}>
  <PageHeader icon={Camera} title="Photos" {count} />
  <nav class="photo-views choice-well scrollbar-hidden" aria-label="Photo views" {@attach SelectionGlide.attach}>
    {#each views as view (view.href)}
      <a href={view.href} class="glide-item" aria-current={current === view.href ? "page" : undefined}>
        {view.label}
        {#if view.href === REVIEW && waiting > 0}
          <span class="badge" aria-label={`${waiting} new`}>{waiting > MAX_BADGE ? `${MAX_BADGE}+` : waiting}</span>
        {/if}
      </a>
    {/each}
  </nav>
</div>

<style>
  .photo-views {
    display: flex;
    width: fit-content;
    max-width: 100%;
    gap: 0.15rem;
    margin-bottom: 1rem;
    overflow-x: auto;
  }

  .photo-views a {
    display: flex;
    align-items: center;
    gap: 0.45rem;
    flex: none;
    min-height: 2.25rem;
    padding-inline: 0.95rem;
    border-radius: var(--radius-sm);
    color: var(--color-text-muted);
    font-weight: 600;
    transition: color var(--duration-fast) var(--ease-default);
  }

  .photo-views a:hover,
  .photo-views a[aria-current] {
    color: var(--color-text-primary);
  }

  .badge {
    padding: 0.1rem 0.4rem;
    border-radius: var(--radius-xs);
    background: var(--entity-accent);
    color: var(--color-accent-950);
    font-size: var(--text-caption);
    line-height: 1.3;
  }

  @media (max-width: 640px) {
    .photo-views { width: 100%; }
    .photo-views a { flex: 1 0 auto; justify-content: center; padding-inline: 0.6rem; }
  }
</style>
