<script lang="ts">
  import { goto } from "$app/navigation";
  import { page } from "$app/state";
  import { Images, Tags, X } from "@lucide/svelte";
  import { Alert, Button } from "@prismedia/ui-svelte";
  import type { EntityCard } from "$lib/api/entities";
  import { fetchPhotoTags, type PhotoFilters, type PhotoTag, type PhotoTags } from "$lib/api/photos";
  import EntityLightbox from "$lib/components/EntityLightbox.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
  import { rulesForPhotos } from "$lib/photos/album-rules";
  import { PhotoControls } from "$lib/photos/photo-controls.svelte";
  import { requestMainScrollTop } from "$lib/stores/main-scroll";
  import NewAlbumDialog from "./NewAlbumDialog.svelte";
  import PhotoBrowser from "./PhotoBrowser.svelte";
  import PhotoTagList from "./PhotoTagList.svelte";
  import PhotoTagShelf from "./PhotoTagShelf.svelte";

  const TAGS_PARAM = "tags";
  const UNTAGGED_PARAM = "untagged";
  /** Most suggestions for narrowing the photos further. */
  const MAX_RELATED = 8;

  const controls = new PhotoControls();

  let tagQuery = $state("");
  let all = $state.raw<PhotoTags | null>(null);
  let matching = $state.raw<PhotoTags | null>(null);
  let error = $state<string | null>(null);
  /** Raised when tags changed, so that they are counted again. */
  let version = $state(0);
  let savingAlbum = $state(false);
  let viewer = $state.raw<{ photos: EntityCard[]; index: number } | null>(null);

  // The choice lives in the address, so that Back, a reload, and links keep it.
  const chosenParam = $derived(page.url.searchParams.get(TAGS_PARAM) ?? "");
  const chosen = $derived(chosenParam.split(",").filter(Boolean));
  const untagged = $derived(page.url.searchParams.has(UNTAGGED_PARAM));
  const browsing = $derived(chosen.length > 0 || untagged);
  const scope = $derived<PhotoFilters>({
    tagIds: chosenParam || undefined,
    untagged: untagged || undefined,
  });

  const shown = $derived.by(() => {
    const term = tagQuery.trim().toLowerCase();
    return (all?.tags ?? []).filter((tag) => tag.name.toLowerCase().includes(term));
  });
  const chosenTags = $derived(chosen.map((id) => ({
    id,
    name: [...(matching?.tags ?? []), ...(all?.tags ?? [])].find((tag) => tag.id === id)?.name,
  })));
  const chosenNames = $derived(chosenTags.flatMap((tag) => tag.name ?? []));
  // A tag that every photo has would not narrow anything.
  const related = $derived((matching?.tags ?? [])
    .filter((tag) => !chosen.includes(tag.id) && tag.count < (matching?.total ?? 0))
    .slice(0, MAX_RELATED));

  $effect(() => {
    void version;
    return load(controls.filters, (tags) => (all = tags));
  });

  $effect(() => {
    void version;
    if (chosen.length === 0) {
      matching = null;
      return;
    }
    return load({ ...controls.filters, ...scope }, (tags) => (matching = tags));
  });

  function load(filters: PhotoFilters, onLoaded: (tags: PhotoTags) => void): () => void {
    const abort = new AbortController();
    fetchPhotoTags(filters, { signal: abort.signal })
      .then((tags) => {
        error = null;
        onLoaded(tags);
      })
      .catch((cause: unknown) => {
        if (!abort.signal.aborted) error = cause instanceof Error ? cause.message : String(cause);
      });
    return () => abort.abort();
  }

  function choose(tags: string[], withoutTags = false) {
    const url = new URL(page.url);
    url.searchParams.delete(TAGS_PARAM);
    url.searchParams.delete(UNTAGGED_PARAM);
    if (tags.length > 0) url.searchParams.set(TAGS_PARAM, tags.join(","));
    if (withoutTags) url.searchParams.set(UNTAGGED_PARAM, "1");
    const starts = !browsing;
    // Back leads from any choice of tags to the overview, however many tags were tried in between.
    void goto(url, { keepFocus: true, noScroll: true, replaceState: browsing && (tags.length > 0 || withoutTags) })
      .then(() => {
        if (starts) requestMainScrollTop();
      });
  }

  function toggle(tag: Pick<PhotoTag, "id">) {
    choose(chosen.includes(tag.id) ? chosen.filter((id) => id !== tag.id) : [...chosen, tag.id]);
  }
</script>

<PhotoBrowser
  {controls}
  {scope}
  {aside}
  lead={browsing ? choice : undefined}
  overview={browsing ? undefined : shelves}
  onPhotosChanged={() => (version += 1)}
  surfaceId="photo-tags"
/>

{#snippet aside()}
  <PhotoTagList
    {chosen}
    onToggle={(id) => toggle({ id })}
    onToggleUntagged={() => choose([], !untagged)}
    bind:query={tagQuery}
    tags={shown}
    {untagged}
    untaggedCount={all?.untagged ?? 0}
  />
{/snippet}

{#snippet choice()}
  <div class="choice">
    <div class="choice-row">
      {#if untagged}
        <Button variant="secondary" size="sm" aria-label="Remove Untagged" onclick={() => choose([])}>Untagged<X class="size-3.5" /></Button>
      {/if}
      {#each chosenTags as tag (tag.id)}
        <Button variant="secondary" size="sm" aria-label={`Remove ${tag.name ?? "tag"}`} onclick={() => toggle(tag)}>
          {tag.name ?? "…"}<X class="size-3.5" />
        </Button>
      {/each}
      {#if chosen.length > 1}
        <Button variant="ghost" size="sm" onclick={() => choose([])}>Clear</Button>
      {/if}
      {#if chosen.length > 0 && chosenNames.length === chosen.length}
        <Button variant="ghost" size="sm" onclick={() => (savingAlbum = true)}><Images class="size-3.5" />Save as smart album</Button>
      {/if}
      {#if matching}<span class="choice-total">{matching.total.toLocaleString()}</span>{/if}
    </div>
    {#if related.length > 0}
      <div class="choice-row">
        <span class="choice-label">Often with</span>
        {#each related as tag (tag.id)}
          <Button variant="outline" size="xs" onclick={() => toggle(tag)}>
            {tag.name}<span class="choice-count">{tag.count.toLocaleString()}</span>
          </Button>
        {/each}
      </div>
    {/if}
  </div>
{/snippet}

{#snippet shelves()}
  {#if error}
    <Alert.Root variant="destructive" class="flex flex-wrap items-center justify-between gap-4 p-4">
      <Alert.Description>{error}</Alert.Description>
      <Button variant="outline" size="sm" onclick={() => (version += 1)}>Retry</Button>
    </Alert.Root>
  {:else if !all}
    <StatePlaceholder icon={Tags} title="Loading tags" busy />
  {:else if shown.length === 0}
    <StatePlaceholder icon={Tags} title={all.tags.length > 0 ? "No matching tags" : "No tagged photos"}>
      {#if all.tags.length === 0 && all.untagged > 0}
        <Button variant="outline" size="sm" onclick={() => choose([], true)}>Show untagged photos</Button>
      {/if}
    </StatePlaceholder>
  {:else}
    <div class="shelves">
      {#each shown as tag (tag.id)}
        <PhotoTagShelf
          {tag}
          filters={controls.filters}
          onChoose={() => toggle(tag)}
          onOpenPhoto={(photos, index) => (viewer = { photos, index })}
        />
      {/each}
    </div>
  {/if}
{/snippet}

<NewAlbumDialog
  open={savingAlbum}
  onClose={() => (savingAlbum = false)}
  rules={rulesForPhotos(controls.filters, chosenNames)}
  suggestedTitle={chosenNames.join(", ")}
/>

{#if viewer}
  <EntityLightbox
    cards={viewer.photos.map((photo) => entityCardToThumbnailCard(photo))}
    initialIndex={viewer.index}
    loop={false}
    onClose={() => (viewer = null)}
    sharedKey="photo-tags"
  />
{/if}

<style>
  .choice,
  .shelves {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
  }

  .choice {
    gap: 0.6rem;
  }

  .shelves {
    gap: 1.1rem;
  }

  .choice-row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.35rem;
  }

  .choice-total {
    margin-left: auto;
  }

  .choice-label {
    margin-right: 0.25rem;
    color: var(--color-text-muted);
    font-size: 0.85rem;
  }

  .choice-total,
  .choice-count {
    color: var(--color-text-muted);
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.75rem;
  }
</style>
