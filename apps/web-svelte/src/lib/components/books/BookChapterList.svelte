<script lang="ts">
  import { BookOpen, Headphones, Layers2 } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import { formatDuration } from "$lib/utils/format";
  import type { BookChapterRow } from "$lib/entities/book-chapter-list";

  interface Props {
    rows: readonly BookChapterRow[];
    primaryColor?: string;
    secondaryColor?: string;
    readingProgressLabel?: string | null;
    playing?: boolean;
    listeningProgressLabel?: string | null;
    onRead: (row: BookChapterRow) => void;
    onListen: (row: BookChapterRow) => void;
    /** Opens both formats of a paired chapter together; omitted when the Book keeps them separate. */
    onCombined?: (row: BookChapterRow) => void;
  }

  let {
    rows,
    primaryColor = "var(--color-accent-400)",
    secondaryColor = "var(--color-accent-200)",
    readingProgressLabel = null,
    playing = false,
    listeningProgressLabel = null,
    onRead,
    onListen,
    onCombined,
  }: Props = $props();
</script>

<section
  class="chapter-section"
  aria-label="Chapters"
  style:--reading-accent={primaryColor}
  style:--listening-accent={secondaryColor}
>
    <ol class="chapter-list">
      {#each rows as row, index (row.id)}
        <li
          class="chapter-row"
          class:is-current={row.isCurrentReading || row.isCurrentAudio}
          style:--chapter-depth={Math.min(row.depth, 3)}
        >
          <div class="progress-rails" aria-hidden="true">
            {#if row.isCurrentReading}
              <span class="progress-rail reading" data-testid={`reading-rail-${row.id}`}></span>
            {/if}
            {#if row.isCurrentAudio}
              <span class="progress-rail listening" data-testid={`listening-rail-${row.id}`}></span>
            {/if}
          </div>

          <span class="chapter-number">{String(index + 1).padStart(2, "0")}</span>
          <div class="chapter-copy">
            <h3>{row.title}</h3>
            {#if row.isCurrentReading || row.isCurrentAudio}
              <div class="current-labels" aria-live="polite">
                {#if row.isCurrentReading}
                  <span class="current-label reading">
                    Reading{readingProgressLabel ? ` · ${readingProgressLabel}` : " here"}
                  </span>
                {/if}
                {#if row.isCurrentAudio}
                  <span class="current-label listening">
                    Listening{listeningProgressLabel ? ` · ${listeningProgressLabel}` : " here"}
                  </span>
                {/if}
              </div>
            {/if}
          </div>

          <div class="chapter-actions">
            {#if row.audioEndSeconds}
              <span class="duration">{formatDuration(row.audioEndSeconds - (row.audioStartSeconds ?? 0))}</span>
            {/if}
            {#if row.readTarget}
              {@const read = row.isCurrentReading ? "Resume reading" : "Read"}
              <Button
                variant="ghost"
                size="detail"
                class="chapter-action read-action"
                aria-label={`${read} ${row.title}`}
                title={`${read} ${row.title}`}
                onclick={() => onRead(row)}
              >
                <BookOpen class="size-detail-icon" />
                <span>{row.isCurrentReading ? "Resume" : read}</span>
              </Button>
            {/if}
            {#if row.audioTrack}
              {@const listen = row.isCurrentAudio ? playing ? "Pause" : "Resume listening" : "Listen"}
              <Button
                variant="ghost"
                size="detail"
                class="chapter-action listen-action"
                aria-label={`${listen}${row.isCurrentAudio ? "" : " to"} ${row.title}`}
                title={`${listen}${row.isCurrentAudio ? "" : " to"} ${row.title}`}
                onclick={() => onListen(row)}
              >
                <Headphones class="size-detail-icon" />
                <span>{row.isCurrentAudio && !playing ? "Resume" : listen}</span>
              </Button>
            {/if}
            {#if onCombined && row.readTarget && row.audioTrack}
              <Button
                variant="ghost"
                size="detail-icon"
                class="chapter-action combined-action"
                aria-label={`Read and listen to ${row.title}`}
                title={`Read & listen to ${row.title}`}
                onclick={() => onCombined(row)}
              >
                <Layers2 class="size-detail-icon" />
              </Button>
            {/if}
          </div>
        </li>
      {/each}
    </ol>
</section>

<style>
  .chapter-list { margin: 0; padding: 0; list-style: none; }
  .chapter-row {
    position: relative;
    display: grid;
    grid-template-columns: 2.6rem minmax(0, 1fr) auto;
    align-items: center;
    gap: .4rem;
    min-height: 3.8rem;
    padding: .5rem .75rem .5rem calc(.85rem + var(--chapter-depth) * .75rem);
    border-bottom: 1px solid var(--color-border-subtle);
  }
  .chapter-row.is-current { background: var(--color-surface-2); }
  .progress-rails { position: absolute; inset: .5rem auto .5rem 0; display: flex; flex-direction: column; }
  .progress-rail { flex: 1; width: 3px; background: var(--reading-accent); }
  .progress-rail.listening { background: var(--listening-accent); }
  .chapter-number, .duration, .current-labels {
    color: var(--color-text-secondary);
    font: var(--text-caption)/1.4 var(--font-body);
  }
  .duration { margin-inline-end: .75rem; }
  h3 { margin: 0; font: 500 0.875rem/1.35 var(--font-body); overflow-wrap: anywhere; }
  .current-labels { display: flex; flex-wrap: wrap; gap: .2rem .85rem; margin-top: .25rem; }
  .chapter-actions { display: flex; align-items: center; gap: var(--spacing-detail-gap); }
  .chapter-actions :global(button) { color: var(--color-text-secondary); }
  .chapter-actions :global(.read-action), .chapter-actions :global(.listen-action) {
    width: 7rem; justify-content: flex-start;
  }
  .is-current .chapter-actions :global(button), .chapter-actions :global(button:hover) { color: var(--color-text-primary); }
  @media (max-width: 920px) {
    .chapter-actions span { display: none; }
    .chapter-actions { gap: 0; }
    .chapter-actions :global(.read-action), .chapter-actions :global(.listen-action), .chapter-actions :global(.combined-action) {
      width: var(--spacing-detail-action); padding: 0; min-width: 0;
    }
    .chapter-row { grid-template-columns: 1.4rem minmax(0, 1fr) auto; padding-inline: .5rem 0; }
    h3 { font-size: 0.8125rem; }
  }
</style>
