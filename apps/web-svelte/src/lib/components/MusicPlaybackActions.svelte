<script lang="ts">
  import { Pause, Play, Shuffle } from "@lucide/svelte";
  import EntityActionButton from "./entities/EntityActionButton.svelte";
  import type { AudioTrackListItemDto } from "$lib/entities/media-view-models";
  import { useAudioPlayback, type PlaybackContext } from "$lib/stores/audio-playback.svelte";

  let { tracks, context, startTrackId }: {
    tracks: AudioTrackListItemDto[];
    context: PlaybackContext;
    /** Start a track's album at the selected song even when shuffling. */
    startTrackId?: string;
  } = $props();

  const playback = useAudioPlayback()!;
  const current = $derived(startTrackId
    ? playback.isCurrent(startTrackId)
    : Boolean(playback.currentTrack) && playback.matchesQueue(tracks));
  const playing = $derived(current && playback.playing);

  function play(shuffle: boolean) {
    if (!shuffle && current && (playing || playback.matchesQueue(tracks))) {
      playback.toggle();
      return;
    }
    playback.play(tracks, startTrackId, context, { shuffle });
  }
</script>

{#if tracks.length > 0}
  <div class="music-controls">
    <EntityActionButton
      label={playing ? "Pause" : "Play"}
      icon={playing ? Pause : Play}
      iconFill="currentColor"
      variant="primary"
      onClick={() => play(false)}
    />
    <EntityActionButton
      label="Shuffle"
      icon={Shuffle}
      title={startTrackId && tracks.length > 1 ? "Play this track first, then shuffle the album" : "Shuffle tracks"}
      onClick={() => play(true)}
    />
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
