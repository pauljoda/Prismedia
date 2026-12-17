<script lang="ts">
  import {
    ArrowDown,
    ArrowUp,
    Minus,
    Check,
    EllipsisVertical,
    Music2,
    Pause,
    Pencil,
    Play,
    Trash2,
    X,
  } from "@lucide/svelte";
  import { Button, buttonVariants, Checkbox, cn, DropdownMenu, TextInput } from "@prismedia/ui-svelte";
  import type { AudioTrackListItemDto } from "$lib/entities/media-view-models";
  import { formatDuration } from "$lib/utils/format";
  import MusicQueueItems from "./MusicQueueItems.svelte";
  import StarRatingPicker from "./StarRatingPicker.svelte";

  interface Props {
    track: AudioTrackListItemDto;
    artworkUrl?: string | null;
    showArtwork?: boolean;
    showTrackContext?: boolean;
    index: number;
    isActive: boolean;
    isPlaying: boolean;
    onPlay: (trackId: string) => void;
    onMoveUp?: () => void;
    onMoveDown?: () => void;
    onRemove?: () => void;
    onQueue?: (next: boolean) => void;
    onRatingChange?: (trackId: string, value: number | null) => void;
    onRename?: (track: AudioTrackListItemDto, title: string) => void | Promise<void>;
    onDelete?: (track: AudioTrackListItemDto) => void;
    onSelectedChange?: (selected: boolean) => void;
    selectable?: boolean;
    selected?: boolean;
    trackHref?: string;
    ratingAriaPrefix?: string;
    /** Explicit number to show in the "#" column, overriding the index-based default. Used so multi-disc albums restart numbering per section. */
    displayNumber?: number;
  }

  let {
    track,
    artworkUrl = null,
    showArtwork = false,
    showTrackContext = true,
    index,
    isActive,
    isPlaying,
    onPlay,
    onMoveUp,
    onMoveDown,
    onRemove,
    onQueue,
    onRatingChange,
    onRename,
    onDelete,
    onSelectedChange,
    selectable = false,
    selected = false,
    trackHref,
    ratingAriaPrefix,
    displayNumber,
  }: Props = $props();

  let renaming = $state(false);
  let renameInput = $state<HTMLInputElement | null>(null);
  let menuTrigger = $state<HTMLButtonElement | null>(null);
  let renameTitle = $state("");
  let renameBusy = $state(false);
  let renameError = $state<string | null>(null);

  const displayTrackNumber = $derived(displayNumber ?? (track.trackNumber ?? index) + 1);
  const isMissing = $derived(track.hasSourceMedia === false || track.isWanted === true);

  function beginRename() {
    renaming = true;
    renameTitle = track.title;
    renameError = null;
  }

  function cancelRename() {
    renaming = false;
    renameTitle = track.title;
    renameError = null;
    menuTrigger?.focus();
  }

  async function saveRename() {
    const title = renameTitle.trim();
    if (!title || !onRename) return;
    if (title === track.title) {
      cancelRename();
      return;
    }

    renameBusy = true;
    renameError = null;
    try {
      await onRename(track, title);
      renaming = false;
      menuTrigger?.focus();
    } catch (err) {
      renameError = err instanceof Error ? err.message : String(err);
    } finally {
      renameBusy = false;
    }
  }

  function handleSelectedChange(event: boolean) {
    onSelectedChange?.(event);
  }
</script>

<!-- svelte-ignore a11y_no_static_element_interactions -->
<!-- svelte-ignore a11y_click_events_have_key_events -->
<div
  class={cn(
    "track-row group/row relative transition-colors duration-fast",
    "before:pointer-events-none before:absolute before:inset-y-0 before:left-0 before:w-[2px] before:transition-all before:duration-normal",
    selectable && "has-selection",
    showArtwork && "has-artwork",
    onRatingChange && "has-editable-rating",
    isMissing ? "is-missing cursor-default" : "cursor-pointer",
    isActive
      ? "bg-surface-2 before:bg-[var(--entity-accent,var(--color-accent-500))]"
      : "hover:bg-surface-2 before:bg-transparent",
  )}
  onclick={(e) => {
    if (isMissing) return;
    // Don't intercept clicks on interactive children (links, buttons, rating stars)
    const target = e.target as HTMLElement;
    if (target.closest("a, button, input, [role='slider'], [role='menu']")) return;
    onPlay(track.id);
  }}
>
  {#if selectable}
    <div class="selection-cell flex items-center justify-center">
      <Checkbox
        checked={selected}
        disabled={isMissing}
        aria-label={`Select ${track.title}`}
        onchange={handleSelectedChange}
      />
    </div>
  {/if}

  {#if showArtwork}
    <div class="artwork-cell">
      {#if artworkUrl}
        <img src={artworkUrl} alt="" loading="lazy" />
      {:else}
        <span class="artwork-placeholder" aria-hidden="true">
          <Music2 class="h-4 w-4" />
        </span>
      {/if}
    </div>
  {/if}

  <div class="index-cell flex items-center justify-end gap-1">
    <span class="track-number text-right font-mono text-[0.72rem] tabular-nums text-muted-foreground">
      {displayTrackNumber}
    </span>
    {#if !isMissing}
      <Button variant="ghost" size="icon"
        type="button"
        onclick={() => onPlay(track.id)}
        aria-label={isPlaying ? `Pause ${track.title}` : isActive ? `Resume ${track.title}` : `Play ${track.title}`}
      >
        {#if isPlaying}
          <Pause fill="currentColor" />
        {:else}
          <Play fill="currentColor" />
        {/if}
      </Button>
    {:else}
      <span class="size-control" aria-hidden="true"></span>
    {/if}
  </div>

  <div class="title-cell min-w-0">
    {#if renaming}
      <div class="flex min-w-0 items-center gap-1.5">
        <TextInput
          bind:ref={renameInput}
          aria-label="Track title"
          size="sm"
          class="min-w-0 flex-1"
          value={renameTitle}
          oninput={(event) => (renameTitle = event.currentTarget.value)}
          disabled={renameBusy}
          onkeydown={(event) => {
            if (event.key === "Enter") void saveRename();
            if (event.key === "Escape") cancelRename();
          }}
        />
        <Button variant="ghost" size="sm"
          type="button"
          class="inline-flex h-7 w-7 items-center justify-center disabled:opacity-40"
          disabled={renameBusy || !renameTitle.trim()}
          aria-label="Save track title"
          onclick={() => void saveRename()}
        >
          <Check class="h-3.5 w-3.5" />
        </Button>
        <Button variant="ghost" size="sm"
          type="button"
          class="inline-flex h-7 w-7 items-center justify-center"
          disabled={renameBusy}
          aria-label="Cancel track rename"
          onclick={cancelRename}
        >
          <X class="h-3.5 w-3.5" />
        </Button>
      </div>
      {#if renameError}
        <p class="mt-0.5 truncate text-[0.68rem] text-error-text">{renameError}</p>
      {/if}
    {:else if trackHref}
      <a
        href={trackHref}
        class={cn(
          "track-title block text-[0.86rem] font-medium leading-tight transition-colors",
          isActive
            ? "text-text-accent hover:text-accent-200"
            : "text-text-primary hover:text-text-accent",
        )}
      >
        {track.title}
      </a>
    {:else}
      <span
        class={cn(
          "track-title block text-[0.86rem] font-medium leading-tight",
          isActive ? "text-text-accent" : "text-text-primary",
        )}
      >
        {track.title}
      </span>
    {/if}
    {#if !renaming && isMissing}
      <p class="mt-1 text-xs text-warning-text">
        Missing · not playable
      </p>
    {/if}
    {#if !renaming && showTrackContext && (track.embeddedArtist || track.embeddedAlbum)}
      <p class="track-subtitle mt-0.5 text-[0.72rem] text-text-muted">
        {track.embeddedArtist ?? ""}
        {#if track.embeddedArtist && track.embeddedAlbum} <span class="text-text-disabled">·</span> {/if}
        {#if track.embeddedAlbum}<span class="text-text-disabled">{track.embeddedAlbum}</span>{/if}
      </p>
    {/if}
  </div>

  <div class={cn(
    "rating-cell transition-opacity duration-fast",
    isMissing ? "opacity-50" : onRatingChange ? "opacity-80 hover:opacity-100 focus-within:opacity-100" : "opacity-60",
  )}>
    {#if isMissing}
      <span class="font-mono text-[0.66rem] text-text-disabled">—</span>
    {:else}
      <StarRatingPicker
        size="sm"
        value={track.rating}
        onChange={onRatingChange ? (v) => onRatingChange!(track.id, v) : undefined}
        readOnly={!onRatingChange}
        ariaLabelPrefix={ratingAriaPrefix ?? `Rate ${track.title} with`}
      />
    {/if}
  </div>

  <div class="time-cell flex flex-col items-end gap-0.5 font-mono text-[0.72rem] tabular-nums text-text-muted">
    {#if track.accessCount > 0}
      <span
        class="inline-flex items-center gap-0.5 text-[0.66rem] text-text-disabled"
        title={track.accessCount === 1 ? "Opened once" : `Opened ${track.accessCount} times`}
      >
        <Play size={10} class="fill-current opacity-70" aria-hidden="true" />
        {track.accessCount}
      </span>
    {/if}
    <span>{formatDuration(track.duration) ?? "—"}</span>
  </div>

  {#if onMoveUp || onMoveDown || onRemove || onRename || onDelete || (onQueue && !isMissing)}
    <div class="actions-cell relative">
      <DropdownMenu.Root>
        <DropdownMenu.Trigger
          bind:ref={menuTrigger}
          aria-label={`Track actions for ${track.title}`}
          class={buttonVariants({ variant: "ghost", size: "icon" })}
        >
          <EllipsisVertical class="size-4" />
        </DropdownMenu.Trigger>
        <DropdownMenu.Content
          align="end"
          class="min-w-44"
          onCloseAutoFocus={(event) => {
            if (!renaming || !renameInput) return;
            event.preventDefault();
            renameInput.focus();
          }}
        >
          <DropdownMenu.Group>
            {#if onQueue && !isMissing}
              <MusicQueueItems {onQueue} />
            {/if}
            {#if onMoveUp}<DropdownMenu.Item onSelect={onMoveUp}><ArrowUp />Move up</DropdownMenu.Item>{/if}
            {#if onMoveDown}<DropdownMenu.Item onSelect={onMoveDown}><ArrowDown />Move down</DropdownMenu.Item>{/if}
            {#if onQueue && !isMissing || onMoveUp || onMoveDown}
              {#if onRename || onDelete || onRemove}<DropdownMenu.Separator />{/if}
            {/if}
            {#if onRename}
              <DropdownMenu.Item onSelect={beginRename}><Pencil />Rename</DropdownMenu.Item>
            {/if}
            {#if onRemove}
              <DropdownMenu.Item variant="destructive" onSelect={onRemove}><Minus />Remove from playlist</DropdownMenu.Item>
            {/if}
            {#if onDelete}
              <DropdownMenu.Item variant="destructive" onSelect={() => onDelete?.(track)}><Trash2 />Delete</DropdownMenu.Item>
            {/if}
          </DropdownMenu.Group>
        </DropdownMenu.Content>
      </DropdownMenu.Root>
    </div>
  {/if}
</div>

<style>
  .track-row {
    display: grid;
    grid-template-columns: auto minmax(0, 1fr) auto auto;
    grid-template-areas: "index title time actions";
    align-items: center;
    column-gap: var(--spacing-detail-gap);
    min-height: 3.5rem;
    padding: .5rem .75rem;
  }

  :global(.track-row) + .track-row {
    border-top: 1px solid var(--color-border-subtle);
  }

  .track-row.is-missing {
    background: color-mix(in srgb, var(--color-warning, #f59e0b) 3%, transparent);
  }

  .track-row.has-selection {
    grid-template-columns: auto auto minmax(0, 1fr) auto auto;
    grid-template-areas: "select index title time actions";
  }

  .track-row.has-artwork {
    grid-template-columns: auto auto minmax(0, 1fr) auto auto;
    grid-template-areas: "index artwork title time actions";
  }

  .track-row.has-selection.has-artwork {
    grid-template-columns: auto auto auto minmax(0, 1fr) auto auto;
    grid-template-areas: "select index artwork title time actions";
  }

  .selection-cell { grid-area: select; justify-self: center; }
  .index-cell { grid-area: index; }
  .track-number { display: none; }
  .artwork-cell { grid-area: artwork; }
  .title-cell { grid-area: title; }
  .rating-cell { display: none; }
  .has-editable-rating .rating-cell {
    display: flex;
    grid-column: 2 / -1;
    justify-self: start;
  }
  .time-cell { grid-area: time; justify-self: end; }
  .actions-cell { grid-area: actions; justify-self: end; }

  .artwork-cell,
  .artwork-cell img,
  .artwork-placeholder {
    width: 2.5rem;
    height: 2.5rem;
  }

  .artwork-cell img,
  .artwork-placeholder {
    display: flex;
    align-items: center;
    justify-content: center;
    border: 1px solid var(--color-border-subtle);
    border-radius: var(--radius-xs);
    background: var(--color-surface-2);
  }

  .artwork-cell img {
    object-fit: cover;
  }

  .artwork-placeholder {
    color: var(--color-text-disabled);
  }

  .track-title,
  .track-subtitle {
    white-space: normal;
    overflow-wrap: anywhere;
  }

  @container track-list (min-width: 36rem) {
    .track-row,
    .track-row.has-selection,
    .track-row.has-artwork,
    .track-row.has-selection.has-artwork {
      grid-template-columns: var(--track-columns);
      grid-template-areas: var(--track-areas);
      column-gap: .75rem;
      padding: .375rem 1rem;
      min-height: 3rem;
    }

    .track-number { display: inline; }
    .rating-cell,
    .has-editable-rating .rating-cell {
      display: flex;
      grid-area: rating;
      justify-self: end;
    }
  }
</style>
