<script lang="ts">
  import { Cpu, Gauge, MonitorPlay, Radio } from "@lucide/svelte";
  import { VIDEO_PLAYBACK_METHOD } from "$lib/api/generated/codes";
  import type { StreamMethod } from "$lib/player/media-badges";

  interface Props {
    /** Delivery method, drives the leading icon. */
    playbackMethod: StreamMethod;
    /** Friendly method name: "Direct Play" / "Direct Stream" / "Transcoding". */
    methodLabel: string;
    /** One-line explanation, shown as the label’s tooltip. */
    methodHint?: string | null;
    /** Short output descriptor for transcoding (e.g. "1080p · H.264 · SDR"). */
    methodDetail?: string | null;
    /** Source resolution tier ("4K", "1080p", …). */
    resolutionLabel?: string | null;
    /** Exact dimensions and codec, shown as the resolution label’s tooltip. */
    videoDetail?: string | null;
    /** Friendly HDR format ("Dolby Vision", "HDR10", …); absent for SDR. */
    dynamicRangeLabel?: string | null;
    /** Active audio format ("Dolby Atmos 7.1", "Dolby Digital+ 5.1", …). */
    audioFormatLabel?: string | null;
    /** Seconds of media buffered ahead of the playhead; null hides the readout. */
    bufferSeconds?: number | null;
    /** Transient player message (e.g. a recovery notice). */
    playerNotice?: string | null;
    title: string | null;
    showControls: boolean;
  }

  let {
    playbackMethod,
    methodLabel,
    methodHint = null,
    methodDetail = null,
    resolutionLabel = null,
    videoDetail = null,
    dynamicRangeLabel = null,
    audioFormatLabel = null,
    bufferSeconds = null,
    playerNotice = null,
    title,
    showControls,
  }: Props = $props();

  const MethodIcon = $derived(
    playbackMethod === VIDEO_PLAYBACK_METHOD.transcode
      ? Cpu
      : playbackMethod === VIDEO_PLAYBACK_METHOD.remux
        ? Radio
        : MonitorPlay,
  );
</script>

<div class="player-top-bar" class:concealed={!showControls}>
  {#if title}
    <div class="now-playing">
      <strong>{title}</strong>
      {#if resolutionLabel}<span>{resolutionLabel}</span>{/if}
    </div>
  {:else}
    <div class="player-specs">
      <span data-testid="playback-method-chip" title={methodHint ?? methodLabel}>
        <MethodIcon class="size-4" />
        {methodLabel}
      </span>
      {#if methodDetail}
        <span class="extra">{methodDetail}</span>
      {/if}
      {#if resolutionLabel}
        <span class="extra" data-testid="resolution-chip" title={videoDetail ?? resolutionLabel}>{resolutionLabel}</span>
      {/if}
      {#if dynamicRangeLabel}
        <span class="extra" data-testid="dynamic-range-chip">{dynamicRangeLabel}</span>
      {/if}
      {#if audioFormatLabel}
        <span class="extra" data-testid="audio-format-chip">{audioFormatLabel}</span>
      {/if}
    </div>
  {/if}
  {#if bufferSeconds != null && Number.isFinite(bufferSeconds)}
    <span class="buffer text-mono-tabular" data-testid="buffer-chip" title="Seconds buffered ahead of the playhead">
      <Gauge class="size-3.5" /> {Math.max(0, bufferSeconds).toFixed(1)}s buffered
    </span>
  {/if}
  {#if playerNotice}
    <span class="notice" role="status">{playerNotice}</span>
  {/if}
</div>

<style>
  .player-top-bar {
    position: absolute;
    inset: 0 0 auto;
    z-index: 15;
    display: flex;
    flex-wrap: wrap;
    justify-content: space-between;
    align-items: center;
    gap: 0.5rem;
    padding: max(0.75rem, env(safe-area-inset-top)) var(--player-chrome-inline-padding) 2.5rem;
    font-size: var(--text-caption);
    font-weight: 500;
    color: rgb(255 255 255 / 88%);
    background: linear-gradient(to bottom, rgb(0 0 0 / 76%), transparent);
    pointer-events: none;
    transition: opacity var(--duration-normal);
  }

  .now-playing {
    display: flex;
    flex-wrap: wrap;
    align-items: baseline;
    gap: 0.25rem 0.75rem;
    margin-right: 8rem;
    color: var(--color-text-muted);
  }

  strong {
    font-size: 0.875rem;
    font-weight: 600;
    color: white;
    overflow-wrap: anywhere;
  }

  .player-specs, span {
    display: flex;
    align-items: center;
    gap: 0.45rem;
  }

  .player-specs { flex-wrap: wrap; }
  .extra, .buffer { display: none; }
  .extra + .extra::before {
    content: "";
    height: 0.75rem;
    border-left: 1px solid rgb(255 255 255 / 30%);
  }
  .notice { flex-basis: 100%; overflow-wrap: anywhere; }
  .concealed { opacity: 0; }

  @container (min-width: 40rem) {
    .now-playing { margin-right: 0; }
    .extra, .buffer { display: flex; }
    .player-specs, .buffer { pointer-events: auto; }
    .concealed :is(.player-specs, .buffer) { pointer-events: none; }
    .buffer { font-size: var(--text-caption); }
  }
</style>
