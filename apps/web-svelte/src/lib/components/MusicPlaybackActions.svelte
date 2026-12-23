<script lang="ts">
  import { onDestroy } from "svelte";
  import type { AudioTrackCollectionResult } from "$lib/entities/audio-track-collections";
  import { Button, DropdownMenu, buttonVariants } from "@prismedia/ui-svelte";
  import MusicQueueItems from "./MusicQueueItems.svelte";
  import { Ellipsis, Pause, Play, Shuffle } from "@lucide/svelte";
  import EntityActionButton from "./entities/EntityActionButton.svelte";
  import type { AudioTrackListItemDto } from "$lib/entities/media-view-models";
  import { useAudioPlayback, type PlaybackContext } from "$lib/stores/audio-playback.svelte";

  let { tracks = [], context = {}, startTrackId, loadQueue, quickPlayTitle, waiting = false }: {
    /** The queue is not known yet: the controls hold their place and take no presses. */
    waiting?: boolean;
    /** Compact play/pause action when the queue belongs to a single grid item. */
    quickPlayTitle?: string;
    tracks?: AudioTrackListItemDto[];
    context?: PlaybackContext;
    /** Large grids resolve their current page only when playback is requested. */
    loadQueue?: (signal: AbortSignal) => Promise<AudioTrackCollectionResult>;
    /** Start a track's album at the selected song even when shuffling. */
    startTrackId?: string;
  } = $props();

  const playback = useAudioPlayback()!;
  const controller = new AbortController();
  onDestroy(() => controller.abort());
  let loaded = $state.raw<AudioTrackCollectionResult>();
  let loading = $state(false);
  let message = $state("");
  const queue = $derived(loaded?.tracks ?? tracks);
  const current = $derived(startTrackId
    ? playback.isCurrent(startTrackId)
    : Boolean(playback.currentTrack) && playback.matchesQueue(queue));
  const playing = $derived(current && playback.playing);

  async function prepare(action: (tracks: AudioTrackListItemDto[], source: PlaybackContext) => void) {
    if (loading) return;
    if (loadQueue && !loaded) {
      loading = true;
      message = "";
      try {
        const result = await loadQueue(controller.signal);
        if (controller.signal.aborted) return;
        if (!result.tracks.length) {
          message = quickPlayTitle ? "No playable tracks." : "No playable tracks on this page.";
          return;
        }
        loaded = result;
      } catch {
        if (!controller.signal.aborted) message = "Couldn’t load tracks. Try again.";
        return;
      } finally {
        loading = false;
      }
    }
    action(queue, loaded ? { albumCoverUrls: loaded.albumCoverUrls } : context);
  }

  function enqueue(next: boolean) {
    void prepare((tracks, source) => {
      const additions = startTrackId ? tracks.filter((track) => track.id === startTrackId) : tracks;
      playback.enqueue(additions, next, source);
    });
  }

  function play(shuffle: boolean) {
    if (!shuffle && current && (playing || playback.matchesQueue(queue))) {
      playback.toggle();
      return;
    }
    void prepare((tracks, source) => {
      // A lazily resolved page may already be playing. A specific song in it still needs selecting.
      if (loadQueue && !startTrackId && !shuffle && playback.playing && playback.matchesQueue(tracks)) return;
      playback.play(tracks, startTrackId, source, { shuffle });
    });
  }
</script>

{#if quickPlayTitle && (loadQueue || tracks.length > 0)}
  <Button size="icon-sm" variant="ghost" disabled={loading}
    title={message || (playing ? "Pause" : "Play")} aria-label={`${playing ? "Pause" : "Play"} ${quickPlayTitle}`}
    onclick={() => play(false)}>
    {#if playing}<Pause />{:else}<Play />{/if}
  </Button>
  {#if message}<span class="text-caption text-error-text" role="alert">{message}</span>{/if}
{:else if loadQueue || tracks.length > 0}
  <div class="music-controls" inert={waiting} class:can-queue={playback.canEditQueue}>
    <EntityActionButton
      disabled={loading}
      title={loadQueue && !playing ? "Play tracks on this page" : undefined}
      label={playing ? "Pause" : "Play"}
      icon={playing ? Pause : Play}
      iconFill="currentColor"
      variant="primary"
      onClick={() => play(false)}
    />
    <EntityActionButton
      disabled={loading}
      label="Shuffle"
      icon={Shuffle}
      title={loadQueue ? "Shuffle tracks on this page" : startTrackId && tracks.length > 1 ? "Play this track first, then shuffle the album" : "Shuffle tracks"}
      onClick={() => play(true)}
    />
    {#if playback.canEditQueue}
      <DropdownMenu.Root>
        <DropdownMenu.Trigger
          aria-label="Queue options"
          title="Queue options"
          disabled={loading}
          class={buttonVariants({ variant: "outline", size: "detail-icon" })}
        >
          <Ellipsis />
        </DropdownMenu.Trigger>
        <DropdownMenu.Content align="end">
          <MusicQueueItems onQueue={enqueue} />
        </DropdownMenu.Content>
      </DropdownMenu.Root>
    {/if}
    {#if loading || message}
      <span class="col-span-full text-sm text-text-muted" role="status">{loading ? "Loading tracks…" : message}</span>
    {/if}
  </div>
{/if}

<style>
  .music-controls {
    display: grid;
    grid-template-columns: repeat(2, minmax(max-content, 1fr));
    width: fit-content;
    gap: var(--spacing-detail-gap);
  }

  .music-controls.can-queue {
    grid-template-columns: repeat(2, minmax(max-content, 1fr)) auto;
  }

  .music-controls :global(.entity-detail-action) {
    min-inline-size: 8rem;
  }

  @media (max-width: 640px) {
    .music-controls {
      width: 100%;
    }
    .music-controls :global(.entity-detail-action) {
      min-inline-size: auto;
    }
  }
</style>
