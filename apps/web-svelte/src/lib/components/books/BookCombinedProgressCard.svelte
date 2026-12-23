<script lang="ts">
  import { BookOpen, Headphones, Pause, Layers2 } from "@lucide/svelte";
  import { Button, Meter, Progress } from "@prismedia/ui-svelte";
  import type { BookSeparateProgress } from "$lib/entities/book-chapter-list";

  interface Props {
    /**
     * Reading and listening of a Book that keeps them separate. When present the card shows two
     * meters and the reason, and offers only each format's own exact resume; nothing switches.
     */
    separate?: BookSeparateProgress | null;
    progressPercent: number;
    progressLabel?: string | null;
    activityLabel?: string | null;
    playing?: boolean;
    /** Resume label for reading; approximate destinations carry "≈". */
    readLabel?: string;
    /** Why the reading destination is where it is, for estimated or fresh positions. */
    readHint?: string | null;
    listenLabel?: string;
    listenHint?: string | null;
    combinedLabel?: string;
    /** Disables reading and listening together when the server reports an alignment gap. */
    combinedDisabled?: boolean;
    /** Card explanation; gap explanations replace the default copy. */
    explanation?: string | null;
    /** Why a format continues at its own position when the newer one could not be carried across. */
    switchNote?: string | null;
    onRead: () => void;
    onListen: () => void;
    onCombined?: () => void;
  }

  let {
    separate = null,
    progressPercent,
    progressLabel = null,
    activityLabel = null,
    playing = false,
    readLabel = "Continue reading",
    readHint = null,
    listenLabel = "Continue listening",
    listenHint = null,
    combinedLabel = "Continue both",
    combinedDisabled = false,
    explanation = null,
    switchNote = null,
    onRead,
    onListen,
    onCombined,
  }: Props = $props();

  const percent = $derived(Math.max(0, Math.min(100, progressPercent)));
  const notes = $derived([readHint, listenHint].filter((note): note is string => Boolean(note)));
</script>

<section class="book-actions" aria-label="Reading and listening">
  {#if separate}
    {#if separate.readingPercent || separate.listeningPercent}
      <div class="meters">
        <Meter value={separate.readingPercent} label="Reading" showValue />
        <Meter value={separate.listeningPercent} label="Listening" showValue />
      </div>
    {/if}
  {:else if progressLabel || percent > 0}
    <div class="progress-heading">
      <span>{progressLabel ?? "Book progress"}</span>
      {#if percent > 0}<span class="percent">{Math.round(percent)}%</span>{/if}
    </div>
    {#if percent > 0}<Progress value={percent} aria-label="Book progress" />{/if}
  {/if}
  {#if activityLabel}<span class="note">{activityLabel}</span>{/if}
  <div class="actions" role="group" aria-label="Book formats">
    <Button variant="outline" size="detail" onclick={onRead}>
      <BookOpen class="size-detail-icon" />
      {readLabel}
    </Button>
    <Button variant="outline" size="detail" onclick={onListen}>
      {#if playing}<Pause class="size-detail-icon" />{:else}<Headphones class="size-detail-icon" />{/if}
      {listenLabel}
    </Button>
    {#if !separate && onCombined}
      <Button variant="primary" size="detail" class="col-span-full" disabled={combinedDisabled} onclick={onCombined}>
        <Layers2 class="size-detail-icon" />
        {combinedLabel}
      </Button>
    {/if}
  </div>
  {#if separate}
    <span class="note">{separate.reason}</span>
  {:else}
    {#each [...notes, explanation, switchNote].filter(Boolean) as note}
      <span class="note">{note}</span>
    {/each}
  {/if}
</section>

<style>
  .book-actions {
    display: grid;
    max-width: 28rem;
    container-type: inline-size;
    gap: .7rem;
  }
  .meters {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 1rem;
  }
  .actions {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: var(--spacing-detail-gap);
  }
  .progress-heading {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: var(--spacing-detail-gap);
  }
  .progress-heading { font: 500 1rem/1.4 var(--font-body); }
  .percent { margin-inline-start: auto; font: .85rem var(--font-body); }
  .note { color: var(--color-text-secondary); font-size: 0.75rem; line-height: 1.4; }
  @container (width < 24rem) {
    .actions :global(button:nth-child(-n+2) svg) { display: none; }
  }
  @container (width < 20rem) {
    .actions :global(button) { height: auto; min-height: var(--spacing-detail-action); white-space: normal; }
  }
</style>
