<script lang="ts">
  import { Calendar, Camera, MapPin, Play } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import type { EntityCard, EntityCardFull } from "$lib/api/entities";
  import { buildLightboxImageSource } from "$lib/components/universal-lightbox-media";
  import { describePhoto } from "$lib/entities/photo-metadata";

  /** One photo as large as the page allows, with when, where, and with what it was taken. */
  interface Props {
    /** The photo's file and facts, once they have loaded. */
    details: EntityCardFull | undefined;
    onOpen: () => void;
    photo: EntityCard;
  }

  let { details, onOpen, photo }: Props = $props();

  /** Address of the last full image that finished loading. */
  let loaded = $state<string | null>(null);

  const isClip = $derived(Number(photo.durationSeconds ?? 0) > 0);
  const preview = $derived(photo.coverThumb2xUrl ?? photo.coverUrl ?? photo.coverThumbUrl);
  const full = $derived(details && !isClip ? buildLightboxImageSource(details)?.src ?? null : null);
  const facts = $derived(details ? describePhoto(details.capabilities) : null);
</script>

<div class="stage">
  <Button variant="ghost" class="stage-photo" aria-label={`Open ${photo.title}`} onclick={onOpen}>
    {#if preview}<img src={preview} alt="" />{/if}
    {#if full}
      <!-- Formats the browser cannot show never finish loading, which leaves the preview in place. -->
      <img src={full} alt="" class:is-loading={loaded !== full} onload={() => (loaded = full)} />
    {/if}
    {#if isClip}<span class="stage-play"><Play class="size-6" /></span>{/if}
  </Button>
  {#if facts}
    <ul class="stage-facts">
      {#if facts.taken}<li><Calendar class="size-4" />{facts.isFileDate ? `File date ${facts.taken}` : facts.taken}</li>{/if}
      {#if facts.location}<li><MapPin class="size-4" />{facts.location}</li>{/if}
      {#if facts.camera}<li><Camera class="size-4" />{facts.camera}</li>{/if}
    </ul>
  {/if}
</div>

<style>
  .stage {
    position: relative;
    height: clamp(17rem, calc(100dvh - var(--review-chrome)), 60rem);
    overflow: hidden;
    border-radius: var(--radius-lg);
    background: #000;
  }

  .stage :global(.stage-photo) {
    display: block;
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    padding: 0;
    border: 0;
    border-radius: inherit;
    background: none;
  }

  img {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    border-radius: inherit;
    object-fit: contain;
  }

  .is-loading {
    visibility: hidden;
  }

  .stage-play {
    position: absolute;
    top: 50%;
    left: 50%;
    display: grid;
    place-items: center;
    width: 3.5rem;
    height: 3.5rem;
    border-radius: var(--radius-lg);
    background: var(--color-surface-1);
    color: #fff;
    translate: -50% -50%;
  }

  .stage-facts {
    position: absolute;
    inset: auto 0 0;
    display: flex;
    flex-wrap: wrap;
    gap: 0.35rem 1.1rem;
    margin: 0;
    padding: 2.75rem 1rem 0.85rem;
    background: linear-gradient(180deg, transparent, rgb(0 0 0 / 0.78));
    color: #f5f5f6;
    font-size: 0.8125rem;
    list-style: none;
    pointer-events: none;
  }

  li {
    display: flex;
    align-items: center;
    gap: 0.4rem;
  }

  li :global(svg) {
    flex: none;
    opacity: 0.7;
  }

  @container (max-width: 720px) {
    .stage {
      height: clamp(15rem, calc(100dvh - var(--review-chrome)), 40rem);
      margin-inline: calc(-1 * var(--spacing-gutter));
      border-radius: 0;
    }

    .stage-facts {
      padding: 2rem 1.25rem 0.7rem;
      font-size: var(--text-caption);
    }
  }
</style>
