<script lang="ts">
  import type { Snippet } from "svelte";

  /** A slide's two halves: words first, then what they are about. Side by side once the stage is wide. */
  let { words, children }: { words: Snippet; children: Snippet } = $props();
</script>

<div class="review-frame">
  <div class="review-words">{@render words()}</div>
  <div class="review-body">{@render children()}</div>
</div>
