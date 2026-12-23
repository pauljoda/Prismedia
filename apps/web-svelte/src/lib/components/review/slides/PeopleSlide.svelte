<script lang="ts">
  import { counted } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewArt from "../ReviewArt.svelte";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, review }: SlideProps<"people"> = $props();
  const first = $derived(card.people[0]);
</script>

<ReviewFrame>
  {#snippet words()}
    <p class="review-note arrive">Most often in the cast</p>
    <h2 class="review-lead arrive" style:--d="80">{review.title(first.titleId).name}</h2>
    <p class="review-note arrive" style:--d="150">In {counted(first.titleCount, "title")}</p>
  {/snippet}
  <div class="cast">
    <div class="lead">
      <span class="face dealt" style:--d="100"><ReviewArt title={review.title(first.titleId)} large round /></span>
      <span class="films">
        {#each first.titleIds.slice(0, 3) as id, index (id)}
          <span class="dealt" style:--d={260 + index * 90} style:--tilt="{[-5, 2, 6][index]}deg"><ReviewArt title={review.title(id)} /></span>
        {/each}
      </span>
    </div>
    <ul>
      {#each card.people.slice(1) as person, index (person.titleId)}
        {@const title = review.title(person.titleId)}
        <li class="review-slip arrive" style:--d={420 + index * 80}>
          <span class="small"><ReviewArt {title} round /></span>
          <span class="text"><b class="review-clip" style:--lines="2">{title.name}</b><span class="quiet">{counted(person.titleCount, "title")}</span></span>
        </li>
      {/each}
    </ul>
  </div>
</ReviewFrame>

<style>
  .cast { display: grid; gap: clamp(1.25rem, 4cqh, 2.5rem); justify-items: center; }
  .lead { display: grid; justify-items: center; gap: 1rem; }
  .face { width: min(44cqw, 30cqh, 17rem); }
  .films { display: flex; gap: 0.75rem; }
  .films > span { width: min(17cqw, 9cqh, 7.5rem); }
  ul { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 0.6rem; width: min(100%, 34rem); }
  li { display: flex; align-items: center; gap: 0.7rem; padding: 0.6rem; }
  .small { flex: none; width: 3rem; }
  .text { min-width: 0; line-height: 1.2; font-size: 0.9375rem; }
  .text b { font-weight: 650; }
  .quiet { font-size: 0.8125rem; }
</style>
