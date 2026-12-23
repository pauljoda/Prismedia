<script lang="ts">
  import { BookOpen, CalendarCheck, CheckCheck, Compass, Headphones, Heart, Moon, Shapes, Sofa, Sunrise, Tv } from "@lucide/svelte";
  import type { Component } from "svelte";
  import { ACTIVITY_REVIEW_ARCHETYPE, type ActivityReviewArchetypeCode } from "$lib/api/generated/codes";
  import { ARCHETYPES, percent } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewArt from "../ReviewArt.svelte";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, review, turn }: SlideProps<"archetype"> = $props();
  const ICONS: Record<ActivityReviewArchetypeCode, Component> = {
    [ACTIVITY_REVIEW_ARCHETYPE.nightOwl]: Moon,
    [ACTIVITY_REVIEW_ARCHETYPE.earlyBird]: Sunrise,
    [ACTIVITY_REVIEW_ARCHETYPE.weekender]: Sofa,
    [ACTIVITY_REVIEW_ARCHETYPE.devotee]: Heart,
    [ACTIVITY_REVIEW_ARCHETYPE.explorer]: Compass,
    [ACTIVITY_REVIEW_ARCHETYPE.finisher]: CheckCheck,
    [ACTIVITY_REVIEW_ARCHETYPE.regular]: CalendarCheck,
    [ACTIVITY_REVIEW_ARCHETYPE.allRounder]: Shapes,
    [ACTIVITY_REVIEW_ARCHETYPE.watcher]: Tv,
    [ACTIVITY_REVIEW_ARCHETYPE.listener]: Headphones,
    [ACTIVITY_REVIEW_ARCHETYPE.reader]: BookOpen,
  };
  const Icon = $derived(ICONS[card.archetype]);
  const title = $derived(card.titleId ? review.title(card.titleId) : null);
  const papers = $derived([3, 2, 1].map((step) => review.turnPaper(turn + step)));
</script>

<ReviewFrame>
  {#snippet words()}
    <p class="review-note arrive">Your habit that stood out</p>
    <h2 class="name arrive" style:--d="80">{ARCHETYPES[card.archetype].name}</h2>
    <p class="review-lead fact arrive" style:--d="180">{ARCHETYPES[card.archetype].fact(percent(card.share), title?.name)}</p>
  {/snippet}
  <div class="emblem">
    {#each papers as paper, index (index)}
      <span class="sheet dealt" style="{paper.style}--d:{index * 110};--tilt:{(3 - index) * 7}deg" aria-hidden="true"></span>
    {/each}
    <span class="sheet top dealt" style:--d="330" aria-hidden="true">
      {#if title}<ReviewArt {title} large />{:else}<Icon />{/if}
    </span>
  </div>
</ReviewFrame>

<style>
  .name { font: 780 clamp(3.4rem, 17cqmin, 9rem) / 0.9 var(--font-heading); letter-spacing: -0.06em; }
  .fact { font-size: clamp(1.15rem, 4.4cqmin, 2rem); line-height: 1.2; font-weight: 550; }
  .emblem { display: grid; place-items: center; }

  .sheet {
    grid-area: 1 / 1;
    width: min(56cqw, 38cqh, 24rem);
    aspect-ratio: 1;
    border-radius: var(--radius-xl);
    background: var(--paper-grain) 0 0 / 256px var(--entity-accent);
    box-shadow: var(--shadow-elevated);
  }

  .top { display: grid; place-items: center; overflow: hidden; background-color: var(--color-text-primary); color: var(--color-accent-950); }
  .top :global(svg:not(.art svg)) { width: 58%; height: 58%; stroke-width: 1.5; }
  .top :global(.art) { width: auto; height: 100%; border-radius: 0; box-shadow: none; }
</style>
