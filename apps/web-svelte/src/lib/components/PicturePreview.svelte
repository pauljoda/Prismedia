<script lang="ts">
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

  // The preview negotiates a stream but never attaches the page's consumption reporter.
  onMount(() => {
    const abort = new AbortController();
    const signal = abort.signal;
    void (async () => {
      const entity = await fetchEntity(entityId, { signal, hideNsfw });
      signal.throwIfAborted();
      if (entity.kind !== ENTITY_KIND.image) {
        const plan = await loadPlaybackPlan(entityId);
        signal.throwIfAborted();
        player = extractVideoPlayerProps(entityId, entity.capabilities, plan);
        if (!player.src && !player.directSrc) error = true;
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
      <VideoPlayer src={source.src} directSrc={source.directSrc} codec={source.codec}
        sourceWidth={source.sourceWidth} sourceHeight={source.sourceHeight}
        streamMethod={source.streamMethod} markers={source.markers} duration={source.duration || undefined}
        trickplayPlaylist={source.trickplayPlaylist} {pictureFilter} autoPlay initialMuted pinControls
        enableKeyboardShortcuts={false} showCastControls={false}
        onForceTranscode={() => negotiateForceTranscodeSrc(entity, null, source.sessionId)} />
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
