<script lang="ts">
  import { onMount } from "svelte";
  import { goto } from "$app/navigation";
  import { Images, Plus, SearchX, Smartphone } from "@lucide/svelte";
  import { Alert, Button, SearchInput } from "@prismedia/ui-svelte";
  import { refreshCollection } from "$lib/api/collections";
  import { PHOTO_ALBUM_KIND, type PhotoAlbumKindCode } from "$lib/api/generated/codes";
  import { fetchPhotoTrips, makeTripAlbum, renameTrip, setTripDismissed, type PhotoTrip } from "$lib/api/photo-map";
  import { fetchPhotoAlbums, type PhotoAlbum } from "$lib/api/photos";
  import { fetchAccessibleLibraryRoots } from "$lib/api/settings";
  import NameInputDialog from "$lib/components/entities/NameInputDialog.svelte";
  import ToolbarShell from "$lib/components/entities/ToolbarShell.svelte";
  import ToolbarPanel from "$lib/components/entities/ToolbarPanel.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { describeRules } from "$lib/photos/album-rules";
  import { usePageSnapshots } from "$lib/stores/page-snapshots.svelte";
  import { formatRelativeTime } from "$lib/utils/format";
  import NewAlbumDialog from "./NewAlbumDialog.svelte";
  import PhotoAlbumCard from "./PhotoAlbumCard.svelte";
  import PhotoPageHeader from "./PhotoPageHeader.svelte";
  import PhotoTripCard from "./PhotoTripCard.svelte";

  const MAX_TRIPS = 3;

  const nsfw = useNsfw();
  const accent = entityAccentForKind(ENTITY_KIND.image);

  let albums = $state.raw<PhotoAlbum[] | null>(null);
  /** Trips that have no album yet, newest first. */
  let trips = $state.raw<PhotoTrip[]>([]);
  let libraries = $state.raw<{ id: string; label: string }[]>([]);
  let error = $state<string | null>(null);
  let attempt = $state(0);
  let query = $state("");
  let creating = $state(false);
  let showsAllTrips = $state(false);
  let dismissing = $state(false);
  /** The trip whose album is being named. */
  let named = $state.raw<PhotoTrip | null>(null);
  let renamed = $state.raw<PhotoTrip | null>(null);

  const terms = $derived(query.trim().toLocaleLowerCase().split(/\s+/).filter(Boolean));
  const matchingTrips = $derived(trips.filter((trip) =>
    matches(trip.name, trip.days.from, trip.days.to, ...trip.stops.map((stop) => stop.name)),
  ));
  const manual = $derived(ofKind(PHOTO_ALBUM_KIND.album));
  const smart = $derived(ofKind(PHOTO_ALBUM_KIND.smart));
  const devices = $derived(ofKind(PHOTO_ALBUM_KIND.device));

  const matchCount = $derived(manual.length + smart.length + devices.length + matchingTrips.length);

  function matches(...fields: (string | null | undefined)[]): boolean {
    if (!terms.length) return true;
    const text = fields.join(" ").toLocaleLowerCase();
    return terms.every((term) => text.includes(term));
  }

  $effect(() => {
    void attempt;
    const abort = new AbortController();
    load(nsfw.mode === "off", abort.signal).catch((cause: unknown) => {
      if (!abort.signal.aborted) error = cause instanceof Error ? cause.message : String(cause);
    });
    return () => abort.abort();
  });

  async function load(hideNsfw: boolean, signal: AbortSignal) {
    const [loaded, found] = await Promise.all([fetchPhotoAlbums(hideNsfw, { signal }), fetchPhotoTrips(hideNsfw, { signal })]);
    albums = loaded;
    trips = found.filter(({ albumId, isDismissed }) => !albumId && !isDismissed);
    error = null;
    // Ratings, tags, and new photos change what rules match. One at a time, to leave the server room for photos.
    let changed = false;
    for (const album of loaded) {
      if (album.kind === PHOTO_ALBUM_KIND.smart && album.canEdit) {
        changed = (await refreshCollection(album.id, { signal })).changed || changed;
      }
    }
    if (changed) albums = await fetchPhotoAlbums(hideNsfw, { signal });
  }

  async function rename(name: string | null) {
    if (!renamed) return;
    await renameTrip(renamed.days, name);
    attempt += 1;
  }

  async function dismiss(trip: PhotoTrip) {
    dismissing = true;
    try {
      await setTripDismissed(trip.days, true);
      trips = trips.filter((other) => other !== trip);
      error = null;
    } catch (cause) {
      error = cause instanceof Error ? cause.message : String(cause);
    } finally {
      dismissing = false;
    }
  }

  onMount(() => {
    void fetchAccessibleLibraryRoots()
      .then((roots) => (libraries = roots))
      .catch(() => {
        // Rules then name the library field instead of the library.
      });
  });

  // Going back shows the same albums at once, so that the page is tall enough to return to its position.
  const snapshots = usePageSnapshots();
  onMount(() => snapshots.registerSurface<{ albums: PhotoAlbum[] | null; trips: PhotoTrip[]; showsAllTrips: boolean; query: string }>("photo-albums", {
    capture: () => ({ albums, trips, showsAllTrips, query }),
    restore: (saved) => ({ albums, trips, showsAllTrips, query } = saved),
  }));

  function ofKind(kind: PhotoAlbumKindCode): PhotoAlbum[] {
    return (albums ?? []).filter((album) => album.kind === kind && matches(album.title, album.location));
  }
</script>

<svelte:head>
  <title>Albums · Prismedia</title>
</svelte:head>

<section
  class="space-y-4"
  style:--entity-accent={accent.primary}
  style:--entity-accent-secondary={accent.secondary}
>
  <PhotoPageHeader />

  {#if error}
    <Alert.Root variant="destructive" class="flex flex-wrap items-center justify-between gap-4 p-4">
      <Alert.Description>{error}</Alert.Description>
      <Button variant="outline" size="sm" onclick={() => (attempt += 1)}>Retry</Button>
    </Alert.Root>
  {/if}

  {#if albums}
    <ToolbarShell>
      <ToolbarPanel compact>
        <div class="album-tools">
          <SearchInput bind:value={query} ariaLabel="Search albums" placeholder="Search albums…" class="min-w-0 flex-[1_1_15rem]" />
          <div class="create-actions">
            <Button variant="outline" size="sm" onclick={() => (creating = true)}><Plus class="size-3.5" />New album</Button>
            <Button variant="outline" size="sm" onclick={() => void goto("/photos/albums/new")}><Plus class="size-3.5" />New smart album</Button>
          </div>
        </div>
      </ToolbarPanel>
    </ToolbarShell>

    {#if terms.length && !matchCount}
      <StatePlaceholder icon={SearchX} title="No matching albums">
        <Button variant="outline" size="sm" onclick={() => (query = "")}>Clear search</Button>
      </StatePlaceholder>
    {/if}

    {#if manual.length || (!terms.length && !smart.length && !devices.length)}
      <section>
        <header><h2>Albums <span class="trip-count">{manual.length.toLocaleString()}</span></h2></header>
        {@render grid(manual)}
      </section>
    {/if}

    {#if smart.length}
      <section>
        <header><h2>Smart albums <span class="trip-count">{smart.length.toLocaleString()}</span></h2></header>
        {@render grid(smart)}
      </section>
    {/if}

    {#if matchingTrips.length > 0}
      <section>
        <header>
          <h2>Suggested albums <span class="trip-count">{matchingTrips.length.toLocaleString()}</span></h2>
          {#if matchingTrips.length > MAX_TRIPS}
            <Button variant="ghost" size="sm" onclick={() => (showsAllTrips = !showsAllTrips)}>
              {#if showsAllTrips}Show fewer{:else}Show all{/if}
            </Button>
          {/if}
        </header>
        <div class="trips" class:is-row={!showsAllTrips}>
          {#each showsAllTrips ? matchingTrips : matchingTrips.slice(0, MAX_TRIPS) as trip (trip.days.from)}
            <PhotoTripCard
              disabled={dismissing}
              onDismiss={() => void dismiss(trip)}
              onMakeAlbum={() => (named = trip)}
              onRename={() => (renamed = trip)}
              {trip}
            />
          {/each}
        </div>
      </section>
    {/if}

    {#if devices.length > 0}
      <section>
        <header><h2>Phones <span class="trip-count">{devices.length.toLocaleString()}</span></h2></header>
        <ul class="devices">
          {#each devices as device (device.id)}
            <li>
              <a class="device" href={`/photos/albums/${device.id}`}>
                <Smartphone class="size-5 shrink-0" />
                <span class="device-name"><span>{device.title}</span><span class="device-meta">{device.location}</span></span>
                <span class="device-state">
                  <span>{device.count.toLocaleString()}</span>
                  {#if device.lastBackupAt}<span class="device-meta">{formatRelativeTime(device.lastBackupAt)}</span>{/if}
                </span>
              </a>
            </li>
          {/each}
        </ul>
      </section>
    {/if}
  {:else if !error}
    <StatePlaceholder icon={Images} title="Loading albums" busy />
  {/if}
</section>

{#snippet grid(shown: PhotoAlbum[])}
  {#if shown.length === 0}
    <p class="none">Select photos on the Timeline to add them to an album.</p>
  {:else}
    <div class="albums">
      {#each shown as album (album.id)}
        <PhotoAlbumCard {album} rules={describeRules(album.ruleTreeJson, libraries)} />
      {/each}
    </div>
  {/if}
{/snippet}

<NewAlbumDialog open={creating} onClose={() => (creating = false)} />

<NewAlbumDialog
  create={async (title) => {
    if (!named) throw new Error("Choose a trip first.");
    return makeTripAlbum(named.days, title, nsfw.mode === "off");
  }}
  onClose={() => (named = null)}
  open={named !== null}
  suggestedTitle={named?.name}
/>

<NameInputDialog
  confirmLabel="Rename"
  initialValue={renamed?.name}
  onClose={() => (renamed = null)}
  onConfirm={rename}
  onReset={renamed?.isRenamed ? () => rename(null) : undefined}
  open={renamed !== null}
  title="Rename trip"
/>

<style>
  .album-tools, .create-actions {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.5rem;
  }

  .create-actions { flex: 0 0 auto; justify-content: end; max-width: 100%; }
  .album-tools { container-type: inline-size; }

  @container (max-width: 34rem) {
    .create-actions { width: 100%; }
    .create-actions :global(button) { flex: 1 1 auto; padding-inline: 0.4rem; }
  }

  header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 1rem;
    min-height: 2rem;
    margin-bottom: 0.75rem;
  }

  h2 {
    margin: 0;
    font-family: var(--font-heading, Geist, sans-serif);
    font-size: 1.15rem;
    font-weight: 600;
  }

  .albums {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(min(9rem, calc(50% - 0.5rem)), 1fr));
    gap: 1.1rem 0.9rem;
  }

  .trips {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(min(21rem, 100%), 1fr));
    gap: 0.9rem;
  }

  .trip-count {
    margin-left: 0.35rem;
    font-weight: 400;
    color: var(--color-text-muted);
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.75rem;
  }

  .none {
    margin: 0;
    color: var(--color-text-muted);
    font-size: 0.9rem;
  }

  .devices {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(min(22rem, 100%), 1fr));
    gap: 0.9rem;
    margin: 0;
    padding: 0;
    list-style: none;
  }

  .device {
    display: flex;
    align-items: center;
    gap: 0.9rem;
    min-width: 0;
    padding: 0.8rem 0.9rem;
    border: 1px solid var(--color-border-subtle);
    border-radius: var(--radius-lg, 12px);
    background: var(--color-surface-1);
    color: var(--color-text-secondary);
    transition: border-color var(--duration-fast, 120ms);
  }

  .device:hover {
    border-color: var(--color-border-default, var(--color-border));
  }

  .device-name,
  .device-state {
    display: grid;
    gap: 0.3rem;
    min-width: 0;
  }

  .device-name {
    flex: 1 1 0;
    color: var(--color-text-primary);
    font-weight: 500;
  }

  .device-name > span {
    overflow-wrap: anywhere;
  }

  .device-state {
    flex: none;
    justify-items: end;
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.8rem;
  }

  .device-meta {
    color: var(--color-text-muted);
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.75rem;
    font-weight: 400;
  }

  /* On phones the newest trips take no more room than one, so that the albums stay in reach. */
  @media (max-width: 767px) {
    .trips.is-row {
      grid-auto-columns: min(21rem, 88%);
      grid-auto-flow: column;
      grid-template-columns: none;
      margin-inline: -1.25rem;
      padding-inline: 1.25rem;
      overflow-x: auto;
      scrollbar-width: none;
    }
  }

  @media (min-width: 768px) {
    .albums {
      grid-template-columns: repeat(auto-fill, minmax(min(14rem, 100%), 1fr));
    }
  }
</style>
