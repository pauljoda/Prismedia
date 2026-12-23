<script lang="ts">
  import { onMount, untrack } from "svelte";
  import { ChevronLeft, ChevronRight, Pause, Play, X } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import { portal } from "$lib/actions/portal";
  import type { Review } from "$lib/review/review";
  import { ReviewPlayer } from "$lib/review/review-player.svelte";
  import { tellReview } from "$lib/review/review-slides";
  import ReviewLayer from "./ReviewLayer.svelte";
  import "./review.css";

  /** A review told full screen, over the app, one sheet of paper at a time. */
  let { review, onclose }: { review: Review; onclose: () => void } = $props();

  const player = untrack(() => new ReviewPlayer(tellReview(review), onclose));
  let story: HTMLElement;

  onMount(() => {
    // The app stays open underneath, so music keeps playing, but nothing in it can be reached.
    const covered = [...document.body.children].filter((element) => element !== story && !element.contains(story) && !element.hasAttribute("inert"));
    covered.forEach((element) => element.setAttribute("inert", ""));
    story.focus({ preventScroll: true });

    let last = performance.now();
    let frame = requestAnimationFrame(function pass(now) {
      player.tick(Math.min(0.1, (now - last) / 1000));
      last = now;
      frame = requestAnimationFrame(pass);
    });
    return () => {
      cancelAnimationFrame(frame);
      covered.forEach((element) => element.removeAttribute("inert"));
    };
  });

  // The next slide's covers are fetched while this one is read, so they are there when the sheet lands.
  $effect(() => {
    const upcoming = player.slides[player.index + 1]?.card;
    if (!upcoming) return;
    for (const [, id] of JSON.stringify(upcoming).matchAll(/"([0-9a-f]{8}-[0-9a-f-]{27})"/g)) {
      const title = review.title(id);
      if (title.large) new Image().src = title.large;
    }
  });

  function holdForKeyboard(event: FocusEvent) {
    // Someone moving through the controls by keyboard is not hurried.
    player.hold("keyboard", (event.target as Element).matches("button:focus-visible"));
  }
</script>

<svelte:window onkeydown={player.onkeydown} />
<svelte:document onvisibilitychange={() => player.hold("hidden", document.hidden)} />

<div class="story" bind:this={story} use:portal role="dialog" aria-modal="true" aria-label="{review.label} in review" tabindex="-1"
  onfocusin={holdForKeyboard} onfocusout={() => player.hold("keyboard", false)}>
  <header class="tray">
    <div class="segments" aria-hidden="true">
      {#each player.slides as slide, index (index)}
        <span><span style:transform="scaleX({player.told(index)})"></span></span>
      {/each}
    </div>
    <div class="controls">
      <p>{review.label}</p>
      <span class="place">{player.index + 1} / {player.slides.length}</span>
      <Button variant="ghost" size="icon" aria-label="Previous" disabled={player.isFirst} onclick={player.previous}><ChevronLeft /></Button>
      <Button variant="ghost" size="icon" aria-label={player.paused ? "Play" : "Pause"} disabled={player.isLast} onclick={player.toggle}>{#if player.paused}<Play />{:else}<Pause />{/if}</Button>
      <Button variant="ghost" size="icon" aria-label="Next" disabled={player.isLast} onclick={player.next}><ChevronRight /></Button>
      <Button variant="ghost" size="icon" aria-label="Close" onclick={onclose}><X /></Button>
    </div>
  </header>
  <div class="stage" {@attach player.gestures}>
    {#each player.layers as layer (layer.key)}
      <ReviewLayer {layer} {player} {review} />
    {/each}
  </div>
  <p class="sr-only" aria-live="polite">{player.slide.spoken}</p>
</div>

<style>
  .story {
    --review-tray: calc(env(safe-area-inset-top) + 3.75rem);
    position: fixed;
    inset: 0;
    z-index: 95;
    overflow: hidden;
    background: var(--color-bg);
    outline: none;
  }

  .stage {
    position: absolute;
    inset: 0;
    overflow: hidden;
    container: stage / size;
    touch-action: none;
    cursor: pointer;
  }

  /* A dark sheet over the top edge keeps the controls readable on every paper. */
  .tray {
    position: absolute;
    inset: 0 0 auto;
    z-index: 2;
    display: grid;
    gap: 0.35rem;
    align-content: end;
    height: var(--review-tray);
    padding: 0 0.75rem 0.3rem 1.25rem;
    background: var(--paper-grain) 0 0 / 256px var(--color-surface-1);
    box-shadow: var(--shadow-elevated);
  }

  .segments { display: flex; gap: 3px; padding-right: 0.5rem; }
  .segments > span { flex: 1; height: 3px; overflow: hidden; border-radius: 2px; background: var(--color-surface-4); }
  .segments > span > span { display: block; height: 100%; background: var(--color-text-primary); transform-origin: 0 50%; }

  .controls { display: flex; align-items: center; gap: 0.15rem; }
  .controls p { flex: 1; min-width: 0; overflow: hidden; font: 650 1rem / 1.2 var(--font-heading); letter-spacing: -0.02em; text-overflow: ellipsis; white-space: nowrap; }
  @media (max-width: 40rem) { .place { display: none; } }
  .place { margin-right: 0.4rem; font-size: 0.8125rem; color: var(--color-text-muted); }
</style>
