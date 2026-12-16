<script lang="ts">
  import { onDestroy } from "svelte";
  import type { AudioTrackCollectionResult } from "$lib/entities/audio-track-collections";
  import { Pause, Play, Shuffle } from "@lucide/svelte";
  import EntityActionButton from "./entities/EntityActionButton.svelte";
  import type { AudioTrackListItemDto } from "$lib/entities/media-view-models";
  import { useAudioPlayback, type PlaybackContext } from "$lib/stores/audio-playback.svelte";

  let { tracks = [], context = {}, startTrackId, loadQueue }: {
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

  async function play(shuffle: boolean) {
    if (loading) return;
    if (!shuffle && current && (playing || playback.matchesQueue(queue))) {
      playback.toggle();
      return;
    }
    if (loadQueue && !loaded) {
      loading = true;
      message = "";
      try {
        const result = await loadQueue(controller.signal);
        if (controller.signal.aborted) return;
        if (!result.tracks.length) {
          message = "No playable tracks on this page.";
          return;
        }
        loaded = result;
        // A fresh page may resolve to the queue already playing. Keep the current song going.
        if (!shuffle && playback.playing && playback.matchesQueue(result.tracks)) return;
      } catch {
        if (!controller.signal.aborted) message = "Couldn’t load tracks. Try again.";
        return;
      } finally {
        loading = false;
      }
    }
    playback.play(queue, startTrackId, loaded ? { albumCoverUrls: loaded.albumCoverUrls } : context, { shuffle });
  }
</script>

{#if loadQueue || tracks.length > 0}
  <div class="music-controls">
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
