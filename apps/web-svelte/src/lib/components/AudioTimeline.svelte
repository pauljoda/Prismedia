<script lang="ts">
  import { Slider } from "@prismedia/ui-svelte";
  import { useAudioPlayback } from "$lib/stores/audio-playback.svelte";
  import { formatDuration } from "$lib/utils/format";

  const playback = useAudioPlayback()!;
  let preview = $state<number | null>(null);
  const duration = $derived(playback.entryDuration);
  // Slider snaps off-grid values via onValueChange. Feed it valid ticks so playback clock
  // updates never become a drag preview. Bound the tick array for long audiobook files.
  const step = $derived(Math.max(1, Math.ceil(duration / 3600)));
  const maximum = $derived(Math.ceil(duration / step) * step || step);
  const position = $derived(Math.floor(playback.entryTime / step) * step);

  function commit(seconds: number) {
    preview = null;
    playback.seek(playback.entryStart + Math.min(seconds, duration));
  }
</script>

<div class="audio-timeline">
  <span>{formatDuration(preview ?? playback.entryTime) ?? "0:00"}</span>
  <Slider type="single" min={0} max={maximum} {step} disabled={!duration}
    value={preview ?? position}
    onValueChange={(time) => preview = time}
    onValueCommit={commit}
    onpointercancel={() => preview = null}
    thumbLabel="Playback position" />
  <span>{formatDuration(duration) ?? "0:00"}</span>
</div>

<style>
  .audio-timeline {
    display: grid;
    align-items: center;
    gap: .75rem;
    grid-template-columns: auto minmax(0, 1fr) auto;
    font: 500 var(--text-caption)/1 var(--font-body);
    color: var(--color-text-muted);
    font-variant-numeric: tabular-nums;
  }
  .audio-timeline :global([data-slot="slider-track"]) { background: #ffffff26; }
  .audio-timeline :global([data-slot="slider-range"]) {
    background: color-mix(in srgb, var(--entity-accent) 68%, white);
  }
  .audio-timeline :global([data-slot="slider-thumb"]) {
    width: .75rem;
    height: .75rem;
    border-radius: 50%;
    border: 0;
  }
</style>
