<script lang="ts">
  import { Button } from "@prismedia/ui-svelte";
  import { ScanLine } from "@lucide/svelte";
  import PictureScrubber from "./PictureScrubber.svelte";
  import { onMount } from "svelte";
  import { fetchEntity, type EntityCardFull } from "$lib/api/entities";
  import { isNsfw } from "$lib/api/capabilities";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import { extractVideoPlayerProps } from "$lib/entities/video-capabilities";
  import { loadPlaybackPlan, negotiateForceTranscodeSrc } from "$lib/player/playback-negotiation";
  import { buildLightboxImageSources } from "./universal-lightbox-media";
  import VideoPlayer from "./VideoPlayer.svelte";
  import NsfwBlur from "./nsfw/NsfwBlur.svelte";

  let { entityId, hideNsfw, pictureFilter }: {
    entityId: string; hideNsfw: boolean; pictureFilter: string;
  } = $props();
  let item = $state.raw<EntityCardFull>();
  let player = $state.raw<ReturnType<typeof extractVideoPlayerProps>>();
  let error = $state(false);
  let imageIndex = $state(0);

  let time = $state(0);
  let playing = $state(false);
  let starting = $state(false);

  // Negotiate only when playback is requested or the catalog has no duration for scrubbing.
  async function play(entity: EntityCardFull, resolveDuration = false) {
    starting = true;
    const plan = await loadPlaybackPlan(entity.id);
    player = extractVideoPlayerProps(entity.id, entity.capabilities, plan);
    starting = false;
    if (resolveDuration && player.duration) return;
    if (player.src || player.directSrc) playing = true;
    else error = true;
  }

  onMount(() => {
    const abort = new AbortController();
    const signal = abort.signal;
    void (async () => {
      const entity = await fetchEntity(entityId, { signal, hideNsfw });
      signal.throwIfAborted();
      if (entity.kind !== ENTITY_KIND.image) {
        player = extractVideoPlayerProps(entityId, entity.capabilities);
        if (!player.duration) await play(entity, true);
        signal.throwIfAborted();
        if (!playing) time = Math.floor(player.duration / 3);
      }
      item = entity;
    })().catch(() => { if (!signal.aborted) error = true; });
    return () => abort.abort();
  });
</script>

{#if error}
  <p role="alert">Couldn’t open this preview. Choose another source.</p>
{:else if item}
  {@const entity = item}
  <NsfwBlur isNsfw={isNsfw(entity.capabilities)} class="w-full">
    {#if player}
      {@const source = player}
      {#if !playing}
        <PictureScrubber {entityId} {hideNsfw} {pictureFilter} {starting}
          duration={source.duration} playlist={source.trickplayPlaylist}
          bind:time onPlay={() => play(entity)} />
      {:else}
        {#if source.duration}
          <Button variant="secondary" size="sm" class="absolute left-1/2 -translate-x-1/2 top-3 z-40"
            onclick={() => playing = false}><ScanLine /> Still preview</Button>
        {/if}
        <VideoPlayer initialTime={time} onTimeUpdate={value => time = value}
          src={source.src} directSrc={source.directSrc} codec={source.codec}
          sourceWidth={source.sourceWidth} sourceHeight={source.sourceHeight}
          streamMethod={source.streamMethod} markers={source.markers} duration={source.duration || undefined}
          trickplayPlaylist={source.trickplayPlaylist} {pictureFilter} autoPlay initialMuted pinControls
          enableKeyboardShortcuts={false} showCastControls={false}
          onForceTranscode={() => negotiateForceTranscodeSrc(entity, null, source.sessionId)} />
      {/if}
    {:else}
      {@const image = buildLightboxImageSources(entity)[imageIndex]}
      {#if image}
        <img alt={entity.title} src={image.src} style:filter={pictureFilter}
          class="absolute inset-0 size-full object-contain" onerror={() => imageIndex++} />
      {:else}
        <p role="alert">This image has no available preview.</p>
      {/if}
    {/if}
  </NsfwBlur>
{:else}
  <p role="status">Loading preview…</p>
{/if}
