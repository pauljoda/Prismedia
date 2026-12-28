<script lang="ts">
  import PrismediaLoadingMark from "./PrismediaLoadingMark.svelte";

  /** The player's place while playback is being prepared: its poster, at the player's own size. */
  let { poster, filmStrip = false }: { poster?: string; filmStrip?: boolean } = $props();
</script>

<div class="stage">
  {#if poster}<img src={poster} alt="" />{/if}
  <div class="wait"><PrismediaLoadingMark compact label="Preparing playback" /></div>
</div>
{#if filmStrip}<div class="strip"></div>{/if}

<style>
  .stage {
    position: relative;
    display: grid;
    aspect-ratio: 16 / 9;
    overflow: hidden;
    border-radius: var(--radius-md);
    background: #000;
  }

  img {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    object-fit: cover;
  }

  .strip {
    height: 52px;
    border-radius: var(--radius-lg);
    background: var(--color-surface-1);
    box-shadow: var(--shadow-card);
  }

  /* Playback is usually ready before anyone could read this. */
  .wait {
    position: relative;
    place-self: center;
    animation: fade-in var(--duration-normal) var(--ease-default) 400ms backwards;
  }
</style>
