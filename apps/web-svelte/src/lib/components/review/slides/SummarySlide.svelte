<script lang="ts">
  import { onMount } from "svelte";
  import { Download, RotateCcw, Share } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import { ReviewPoster } from "$lib/review/review-poster";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, review, player }: SlideProps<"summary"> = $props();
  let canvas: HTMLCanvasElement;
  let file = $state<File | null>(null);
  let failed = $state(false);
  /** Sharing files needs a secure page, so on a plain home network only saving is offered. */
  const canShare = $derived(file !== null && typeof navigator.canShare === "function" && navigator.canShare({ files: [file] }));

  onMount(() => {
    const poster = new ReviewPoster(canvas, review, card);
    poster.draw().then(() => poster.file()).then((made) => (file = made), () => (failed = true));
  });

  function save() {
    if (!file) return;
    const url = URL.createObjectURL(file);
    Object.assign(document.createElement("a"), { href: url, download: file.name }).click();
    setTimeout(() => URL.revokeObjectURL(url), 10_000);
  }

  function share() {
    // Closing the share sheet rejects, and there is nothing to do about it.
    if (file) void navigator.share({ files: [file] }).catch(() => {});
  }
</script>

<ReviewFrame>
  {#snippet words()}
    <h2 class="review-lead arrive">{review.label} in one picture</h2>
    <div class="actions arrive" style:--d="120">
      <Button variant="primary" disabled={!file} onclick={save}><Download />Save image</Button>
      {#if canShare}<Button variant="secondary" onclick={share}><Share />Share</Button>{/if}
      <Button variant="secondary" onclick={() => player.show(0)}><RotateCcw />Start over</Button>
    </div>
    {#if failed}<p class="review-note" role="alert">The picture could not be made.</p>{/if}
  {/snippet}
  <div class="picture dealt" style:--d="160" style:--tilt="1.5deg"><canvas bind:this={canvas} aria-hidden="true"></canvas></div>
</ReviewFrame>

<style>
  .actions { display: flex; flex-wrap: wrap; gap: 0.5rem; }
  .picture { justify-self: center; width: min(100%, 78cqh * 9 / 16, (100cqh - 17rem) * 9 / 16); overflow: hidden; border-radius: var(--radius-lg); box-shadow: var(--shadow-elevated); }

  canvas { display: block; width: 100%; height: auto; }

  @container stage (min-width: 48rem) and (min-aspect-ratio: 1 / 1) {
    .picture { width: min(100%, (100cqh - 9rem) * 9 / 16); }
  }
</style>
