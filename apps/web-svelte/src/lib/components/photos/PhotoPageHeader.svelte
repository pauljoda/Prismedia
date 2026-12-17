<script lang="ts">
  import { page } from "$app/state";
  import { Camera } from "@lucide/svelte";
  import { fetchPhotosToReview } from "$lib/api/photo-review";
  import { PHOTO_REVIEW_LIST } from "$lib/api/generated/codes";
  import PageHeader from "$lib/components/PageHeader.svelte";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { photoTrashOf } from "$lib/photos/photo-trash.svelte";
  import { useNavCustomization } from "$lib/stores/nav-customization.svelte";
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
  const navigation = useNavCustomization();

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

<div class="photo-header library-index" style:--library-accent={navigation.sectionFor("/photos")?.accent}>
  <PageHeader icon={Camera} title="Photos" {count} />
  <nav class="photo-views" aria-label="Photo views">
    {#each views as view (view.href)}
      <a href={view.href} aria-current={current === view.href ? "page" : undefined}>
        {view.label}
        {#if view.href === REVIEW && waiting > 0}
          <span class="badge" aria-label={`${waiting} new`}>{waiting > MAX_BADGE ? `${MAX_BADGE}+` : waiting}</span>
        {/if}
      </a>
    {/each}
  </nav>
</div>

<style>
  .photo-header {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.3rem 2rem;
    container-type: inline-size;
  }

  .photo-views {
    display: flex;
    gap: 0.25rem;
    flex-wrap: wrap;
  }

  .photo-views a {
    position: relative;
    display: flex;
    align-items: center;
    gap: 0.45rem;
    flex: none;
    padding: 0.85rem 0.8rem;
    color: var(--color-text-muted);
    font-size: 0.93rem;
    font-weight: 500;
    line-height: 1;
    transition: color var(--duration-fast, 120ms);
  }

  @container (max-width: 42rem) {
    .photo-views { width: 100%; justify-content: space-between; gap: 0; }
    .photo-views a { padding-inline: 0.15rem; font-size: 0.82rem; gap: 0.2rem; }
    .photo-views a[aria-current]::after { inset-inline: 0.15rem; }
  }

  .photo-views a:hover,
  .photo-views a[aria-current] {
    color: var(--color-text-primary);
  }

  .badge {
    margin-block: -0.2rem;
    padding: 0.2rem 0.3rem;
    border-radius: var(--radius-xs, 4px);
    background: var(--color-surface-3);
    color: var(--color-text-secondary);
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.7rem;
  }

  .photo-views a[aria-current]::after {
    position: absolute;
    inset: auto 0.8rem 0.25rem;
    height: 2px;
    border-radius: 1px;
    background: var(--library-accent, var(--entity-accent));
    content: "";
  }
</style>
