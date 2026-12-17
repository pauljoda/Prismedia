<script lang="ts">
  import { cn } from "@prismedia/ui-svelte";
  import {
    captionClassName,
    type SubtitleAppearance,
  } from "$lib/player/subtitle-appearance";
  import type { VideoSubtitleTrack } from "$lib/player/subtitle-types";
  import AssSubtitleOverlay from "./AssSubtitleOverlay.svelte";

  interface Props {
    activeCueText?: string | null;
    appearance: SubtitleAppearance;
    assTrack?: VideoSubtitleTrack | null;
    showTextCue?: boolean;
    controlsVisible?: boolean;
    videoEl?: HTMLVideoElement | null;
  }

  let {
    activeCueText = null,
    appearance,
    assTrack = null,
    showTextCue = false,
    controlsVisible = false,
    videoEl = null,
  }: Props = $props();
</script>

{#if assTrack}
  {#key assTrack.id}
    <AssSubtitleOverlay
      {videoEl}
      sourceUrl={assTrack.sourceUrl ?? ""}
      opacity={appearance.opacity}
    />
  {/key}
{/if}

{#if activeCueText && showTextCue}
  <div
    class="pointer-events-none absolute inset-x-0 flex justify-center px-4"
    class:controls-visible={controlsVisible}
    style:top="min({appearance.positionPercent}%, calc(100% - var(--caption-clearance, 0px)))"
    style:transform="translateY(-100%)"
    style:opacity={appearance.opacity}
  >
    <div
      class={cn(
        captionClassName(appearance.style),
        "max-w-[86%] whitespace-pre-line text-center font-medium leading-snug",
      )}
      style:font-size="{appearance.fontScale * 1.05}rem"
    >
      {activeCueText}
    </div>
  </div>
{/if}


<style>
  /* Reserve the timeline and transport rows only while they cover the picture. */
  .controls-visible {
    --caption-clearance: calc(var(--player-chrome-bottom) + var(--player-button-size) + 1.75rem);
  }

  @container (width < 40rem) and (min-height: 24rem) {
    .controls-visible {
      --caption-clearance: calc(var(--player-chrome-bottom) + 2 * var(--player-button-size) + 3rem);
    }
  }
</style>
