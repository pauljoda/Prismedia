<script lang="ts">
  import { onDestroy, onMount } from "svelte";
  import { ArrowDown, Check, Heart, ImageOff, Trash2, Undo2 } from "@lucide/svelte";
  import { Alert, Button, Progress, buttonVariants, cn } from "@prismedia/ui-svelte";
  import { fetchEntity, type EntityCard, type EntityCardFull } from "$lib/api/entities";
  import { updateEntityFlags, updateEntityRating } from "$lib/api/entity-mutations";
  import type { Place } from "$lib/api/photo-map";
  import { organizeNewPhotos, suggestPhotoPlace, type PhotoPlaceSuggestion } from "$lib/api/photo-review";
  import { fetchPhotoTags, updatePhotoTags } from "$lib/api/photos";
  import { PHOTO_REVIEW_LIST, type PhotoReviewListCode } from "$lib/api/generated/codes";
  import { getCapability } from "$lib/api/capabilities";
  import EntityLightbox from "$lib/components/EntityLightbox.svelte";
  import StarRatingPicker from "$lib/components/StarRatingPicker.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import { DateField } from "$lib/components/forms";
  import { buildLightboxImageSource } from "$lib/components/universal-lightbox-media";
  import { CAPABILITY_KIND, RELATIONSHIP_CODE } from "$lib/entities/entity-codes";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
  import { createNavigationKeyHandler } from "$lib/keyboard/navigation-keyboard";
  import { PhotoReviewSession, QUICK_TAG_LIMIT, REVIEW_DECISION } from "$lib/photos/photo-review.svelte";
  import type { PhotoTrash } from "$lib/photos/photo-trash.svelte";
  import { TRASH_VIEW } from "$lib/photos/review-lists";
  import PhotoCover from "../PhotoCover.svelte";
  import PlaceField from "../PlaceField.svelte";
  import PhotoQuickTags from "./PhotoQuickTags.svelte";
  import PhotoStage from "./PhotoStage.svelte";
  import PhotoTagsDialog from "./PhotoTagsDialog.svelte";

  /** Goes through a list one photo at a time, with a key for every decision. */
  interface Props {
    hideNsfw: boolean;
    list: PhotoReviewListCode;
    /** Reports that a decision may have changed what the lists hold. */
    onChanged: () => void;
    trash: PhotoTrash;
  }

  let { hideNsfw, list, onChanged, trash }: Props = $props();

  /** Photos after the current one whose files and facts load ahead. */
  const LOOK_AHEAD = 2;
  const STRIP_BEFORE = 3;
  const STRIP_LENGTH = 10;
  const STRIP_TILE = { width: 84, height: 56 };
  /** Time of day for photos of which only the day is known. */
  const MIDDAY = "T12:00:00";

  let session = $state.raw(createSession());
  let root = $state<HTMLElement | null>(null);
  let details = $state.raw<Record<string, EntityCardFull>>({});
  /** Tags that were changed here, which the loaded details do not know about. */
  let editedTags = $state.raw<Record<string, string[]>>({});
  let quickTags = $state.raw<string[]>([]);
  let lastTags = $state.raw<string[]>([]);
  /** The day entered for the current photo; null until someone touches the field. */
  let enteredDay = $state<string | null>(null);
  let lastDay = $state("");
  /** Guesses for photos without a place, which are null where there is nothing to go by. */
  let suggestions = $state.raw<Record<string, PhotoPlaceSuggestion | null>>({});
  /** The place chosen for the current photo, null once cleared; undefined until someone touches the field. */
  let enteredPlace = $state.raw<Place | null>();
  let lastPlace = $state.raw<Place | null>(null);
  let actionError = $state<string | null>(null);
  let viewing = $state(false);
  let tagging = $state(false);
  let keepingAll = $state(false);

  const needsDate = $derived(list === PHOTO_REVIEW_LIST.noDate);
  const needsPlace = $derived(list === PHOTO_REVIEW_LIST.noPlace);
  const photo = $derived(session.current);
  const tags = $derived(photo ? tagsOf(photo.id) : []);
  const repeatable = $derived(lastTags.some((name) => !tags.includes(name)));
  const rating = $derived(Number(photo?.rating ?? 0) || null);
  const day = $derived(enteredDay ?? (photo ? fileDay(photo.id) || lastDay : ""));
  const suggestion = $derived(photo ? suggestions[photo.id] : undefined);
  // The last place is only offered once it is known that no other photo gives a better hint.
  const place = $derived(enteredPlace !== undefined ? enteredPlace : suggestion === null ? lastPlace : suggestion?.place ?? null);
  const placeNote = $derived.by(() => {
    if (!place || enteredPlace !== undefined) return undefined;
    return suggestion ? `suggested, ${suggestion.minutesApart.toLocaleString()} min apart` : "suggested, same as the last one";
  });
  const missing = $derived((needsDate && !day) || (needsPlace && !place));
  const strip = $derived.by(() => {
    const start = Math.max(0, Math.min(session.index - STRIP_BEFORE, session.entries.length - STRIP_LENGTH));
    return session.entries.slice(start, start + STRIP_LENGTH).map((entry, offset) => ({ ...entry, index: start + offset }));
  });
  const error = $derived(actionError ?? session.error);
  const kept = $derived(session.count(REVIEW_DECISION.kept));
  const trashed = $derived(session.count(REVIEW_DECISION.trashed));

  $effect(() => {
    for (const { photo } of session.entries.slice(session.index, session.index + LOOK_AHEAD + 1)) {
      void loadDetails(photo);
      if (needsPlace) void loadSuggestion(photo.id);
    }
  });

  onMount(() => {
    void session.load();
    fetchPhotoTags({ hideNsfw: hideNsfw || undefined })
      .then((all) => (quickTags = all.tags.slice(0, QUICK_TAG_LIMIT).map((tag) => tag.name)))
      .catch(() => {
        // Without suggestions, tags can still be typed.
      });
  });

  onDestroy(() => session.dispose());

  function createSession() {
    return new PhotoReviewSession(list, trash, hideNsfw);
  }

  function restart() {
    session.dispose();
    session = createSession();
    void session.load();
  }

  const loading = new Set<string>();

  async function loadDetails(photo: EntityCard) {
    if (loading.has(photo.id)) return;
    loading.add(photo.id);
    try {
      const loaded = await fetchEntity(photo.id, { hideNsfw });
      details = { ...details, [photo.id]: loaded };
      const full = Number(photo.durationSeconds ?? 0) > 0 ? null : buildLightboxImageSource(loaded)?.src;
      if (full) new Image().src = full;
    } catch {
      // The preview stays; the next visit to the photo tries again.
      loading.delete(photo.id);
    }
  }

  const guessing = new Set<string>();

  async function loadSuggestion(id: string) {
    if (guessing.has(id)) return;
    guessing.add(id);
    // A guess that failed to load counts as none, since a place can be chosen without it.
    const found = await suggestPhotoPlace(id, hideNsfw).catch(() => null);
    suggestions = { ...suggestions, [id]: found };
  }

  function tagsOf(id: string): string[] {
    return editedTags[id]
      ?? details[id]?.relationships.find((group) => group.code === RELATIONSHIP_CODE.tags)?.entities.map((tag) => tag.title)
      ?? [];
  }

  /** The day the file itself was dated, as a starting point for photos without a date. */
  function fileDay(id: string): string {
    return getCapability(details[id]?.capabilities ?? [], CAPABILITY_KIND.photoMetadata)?.takenAt?.slice(0, 10) ?? "";
  }

  async function decide(decision: () => Promise<void>) {
    if (!photo) return;
    if (tags.length > 0) lastTags = tags;
    actionError = null;
    clearEntered();
    await decision();
    onChanged();
  }

  const moveToTrash = () => decide(() => session.moveToTrash());
  const skip = () => decide(() => session.skip());

  async function keep() {
    if (missing) return;
    if (needsPlace && place) {
      const chosen = place;
      lastPlace = chosen;
      return decide(() => session.keepWithPlace(chosen));
    }
    if (!needsDate) return decide(() => session.keep());
    lastDay = day;
    // A date that only lost its meaning as "file date" keeps its time.
    const recorded = photo && getCapability(details[photo.id]?.capabilities ?? [], CAPABILITY_KIND.photoMetadata)?.takenAt;
    const takenAt = recorded?.startsWith(day) ? recorded : `${day}${MIDDAY}`;
    return decide(() => session.keepWithDate(takenAt));
  }

  /** Whatever was entered belongs to the photo it was entered for. */
  function clearEntered() {
    enteredDay = null;
    enteredPlace = undefined;
  }

  async function undo() {
    actionError = null;
    clearEntered();
    await session.undo();
    onChanged();
  }

  /** Shows a change at once and takes it back when it could not be saved. */
  async function change(apply: () => void, revert: () => void, save: () => Promise<unknown>) {
    apply();
    try {
      await save();
      actionError = null;
    } catch (cause) {
      revert();
      actionError = cause instanceof Error ? cause.message : String(cause);
    }
  }

  function toggleFavorite() {
    if (!photo) return;
    const { id, isFavorite } = photo;
    void change(
      () => session.update(id, { isFavorite: !isFavorite }),
      () => session.update(id, { isFavorite }),
      () => updateEntityFlags(id, { isFavorite: !isFavorite }),
    );
  }

  function rate(value: number | null) {
    if (!photo) return;
    const { id, rating: before } = photo;
    void change(
      () => session.update(id, { rating: value }),
      () => session.update(id, { rating: before }),
      () => updateEntityRating(id, value),
    );
  }

  function changeTags(add: string[], remove: string[]) {
    if (!photo || !details[photo.id]) return;
    const { id } = photo;
    const before = tagsOf(id);
    const after = [...before.filter((name) => !remove.includes(name)), ...add];
    void change(
      () => (editedTags = { ...editedTags, [id]: after }),
      () => (editedTags = { ...editedTags, [id]: before }),
      async () => {
        await updatePhotoTags([id], add, remove);
        onChanged();
      },
    );
  }

  function toggleTag(name: string) {
    if (tags.includes(name)) changeTags([], [name]);
    else changeTags([name], []);
  }

  function repeatTags() {
    if (repeatable) changeTags(lastTags.filter((name) => !tags.includes(name)), []);
  }

  async function reloadTags() {
    if (!photo) return;
    const { id } = photo;
    const { [id]: _edited, ...others } = editedTags;
    details = { ...details, [id]: await fetchEntity(id, { hideNsfw }) };
    editedTags = others;
    onChanged();
  }

  async function keepAll() {
    await organizeNewPhotos({ hideNsfw, excludedPhotoIds: trash.ids });
    restart();
    onChanged();
  }

  function goTo(index: number) {
    if (index < 0 || index >= session.entries.length) return;
    clearEntered();
    session.goTo(index);
  }

  const navigate = createNavigationKeyHandler({
    // Nothing focused means the page itself; dialogs and the viewer keep their own focus.
    scope: () => (document.activeElement === document.body ? null : root),
    prev: () => goTo(session.index - 1),
    next: () => goTo(session.index + 1),
    extraKeys: {
      ArrowDown: () => void skip(),
      Enter: () => void keep(),
      f: toggleFavorite,
      x: () => void moveToTrash(),
      z: () => void undo(),
      "0": repeatTags,
      ...Object.fromEntries(Array.from({ length: QUICK_TAG_LIMIT }, (_, index) => [String(index + 1), () => {
        if (quickTags[index]) toggleTag(quickTags[index]);
      }])),
    },
  });

  function handleKeydown(event: KeyboardEvent) {
    // Holding a key must not run through the list, and Enter presses the control that has the focus.
    if (event.repeat) return;
    if (event.key === "Enter" && event.target instanceof Element && event.target.closest("a, button")) return;
    navigate(event);
  }

  /** A button pressed with the pointer gives the focus back, so that Enter means Keep again. */
  function releaseFocus(event: MouseEvent) {
    if (event.detail > 0 && document.activeElement instanceof HTMLElement && root?.contains(document.activeElement)
      && document.activeElement.closest("button")) document.activeElement.blur();
  }
</script>

<svelte:window onkeydown={handleKeydown} />

<!-- svelte-ignore a11y_click_events_have_key_events, a11y_no_static_element_interactions -->
<div class="deck" class:has-field={needsDate || needsPlace} bind:this={root} onclick={releaseFocus}>
  <div class="deck-status">
    <span class="deck-left">{session.loaded ? `${session.left.toLocaleString()} left` : ""}</span>
    <Progress class="h-1 flex-1" value={session.total - session.left} max={Math.max(1, session.total)} aria-label="Reviewed" />
    <Button variant="ghost" size="sm" disabled={!session.canUndo} onclick={undo}><Undo2 class="size-4" />Undo<kbd>Z</kbd></Button>
    {#if list === PHOTO_REVIEW_LIST.new && session.left > 1}
      <Button variant="ghost" size="sm" onclick={() => (keepingAll = true)}>Keep all</Button>
    {/if}
  </div>

  {#if error}
    <Alert.Root variant="destructive" class="flex flex-wrap items-center justify-between gap-4 p-3">
      <Alert.Description>{error}</Alert.Description>
      {#if session.entries.length === 0}<Button variant="outline" size="sm" onclick={restart}>Retry</Button>{/if}
    </Alert.Root>
  {/if}

  {#if photo}
    <div class="deck-body">
      <div class="deck-main">
        <PhotoStage {photo} details={details[photo.id]} onOpen={() => (viewing = true)} />
        <div class="strip">
          {#each strip as entry (entry.photo.id)}
            <div class="strip-tile" class:is-current={entry.index === session.index} class:is-decided={entry.decision !== null}>
              <PhotoCover label={`Go to ${entry.photo.title}`} photo={entry.photo} {...STRIP_TILE} onOpen={() => goTo(entry.index)} />
              {#if entry.decision === REVIEW_DECISION.kept}
                <span class="mark"><Check class="size-3" aria-label="Kept" /></span>
              {:else if entry.decision === REVIEW_DECISION.trashed}
                <span class="mark is-trashed"><Trash2 class="size-3" aria-label="In trash" /></span>
              {/if}
            </div>
          {/each}
        </div>
        {#if needsDate}
          <form class="field" onsubmit={(event) => { event.preventDefault(); void keep(); }}>
            <DateField label="Taken on" value={day} onChange={(next) => (enteredDay = next)} />
          </form>
        {:else if needsPlace}
          <div class="field"><PlaceField note={placeNote} onChange={(next) => (enteredPlace = next)} value={place} /></div>
        {/if}
        <div class="actions">
          <Button variant="secondary" class="action" onclick={moveToTrash}><Trash2 class="size-4" />Trash<kbd>X</kbd></Button>
          <Button variant="secondary" class="action is-small" aria-label="Skip" onclick={skip}><ArrowDown class="size-4" /><span>Skip</span><kbd>↓</kbd></Button>
          <Button variant="secondary" class="action is-small" aria-label="Favorite" aria-pressed={photo.isFavorite} onclick={toggleFavorite}>
            <Heart class={photo.isFavorite ? "size-4 fill-current" : "size-4"} /><span>Favorite</span><kbd>F</kbd>
          </Button>
          <Button class="action is-main" disabled={missing} onclick={keep}><Check class="size-4" />{needsDate ? "Save date" : needsPlace ? "Save place" : "Keep"}<kbd>↵</kbd></Button>
        </div>
      </div>
      <aside class="deck-side">
        <h2>Tags</h2>
        <PhotoQuickTags
          disabled={!details[photo.id]}
          names={tags}
          onMore={() => (tagging = true)}
          onRepeat={repeatable ? repeatTags : undefined}
          onToggle={toggleTag}
          quick={quickTags}
        />
        <h2 class="rating-title">Rating</h2>
        <div class="rating"><StarRatingPicker value={rating} onChange={rate} compactLabels size="sm" ariaLabelPrefix="Rate" /></div>
      </aside>
    </div>
  {:else if session.finished && session.total === 0}
    <StatePlaceholder icon={Check} title="Nothing to review" />
  {:else if session.finished}
    <StatePlaceholder icon={Check} title={[`${kept.toLocaleString()} kept`, `${trashed.toLocaleString()} in trash`].join(", ")}>
      <div class="finished">
        <Button variant="outline" size="sm" onclick={restart}>Start again</Button>
        {#if trashed > 0}<a class={cn(buttonVariants({ variant: "outline", size: "sm" }))} href={`/photos/review?list=${TRASH_VIEW}`}>Open trash</a>{/if}
      </div>
    </StatePlaceholder>
  {:else if !error}
    <StatePlaceholder icon={ImageOff} title="Loading photos" busy />
  {/if}
</div>

{#if viewing && photo}
  <EntityLightbox
    cards={[entityCardToThumbnailCard(photo)]}
    initialIndex={0}
    loop={false}
    onClose={() => (viewing = false)}
    onRatingChange={(id, value) => session.update(id, { rating: value })}
  />
{/if}

<PhotoTagsDialog
  open={tagging}
  hideNsfw={hideNsfw || undefined}
  photoId={photo?.id ?? null}
  onClose={() => (tagging = false)}
  onSaved={reloadTags}
/>

<ConfirmDialog
  open={keepingAll}
  title={`Keep all ${session.left.toLocaleString()} new photos?`}
  message="The other lists still show photos that need a decision. This cannot be undone."
  confirmLabel="Keep all"
  onConfirm={keepAll}
  onClose={() => (keepingAll = false)}
/>

<style>
  /* Everything on the page besides the photo. */
  .deck {
    --review-chrome: 24.5rem;

    display: grid;
    grid-template-columns: minmax(0, 1fr);
    gap: 0.75rem;
  }

  .deck.has-field {
    --review-chrome: 29.5rem;
  }

  .deck-status {
    display: flex;
    align-items: center;
    gap: 0.75rem;
    min-height: 2rem;
  }

  .deck-left {
    min-width: 4.5rem;
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.85rem;
    white-space: nowrap;
  }

  .deck-body {
    display: flex;
    align-items: flex-start;
    gap: 1.1rem;
  }

  .deck-main {
    display: grid;
    flex: 1 1 0;
    grid-template-columns: minmax(0, 1fr);
    gap: 0.75rem;
    min-width: 0;
  }

  .deck :global(kbd) {
    display: inline-grid;
    flex: none;
    place-items: center;
    min-width: 1.25rem;
    height: 1.25rem;
    padding-inline: 0.25rem;
    border: 1px solid currentColor;
    border-radius: var(--radius-xs, 4px);
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.68rem;
    line-height: 1;
    opacity: 0.55;
  }

  .strip {
    display: flex;
    gap: 0.4rem;
    overflow: hidden;
    padding: 2px;
  }

  .strip-tile {
    position: relative;
    isolation: isolate;
    flex: 0 1 84px;
    min-width: 0;
    border-radius: var(--radius-sm, 6px);
  }

  .strip-tile.is-decided :global(img) {
    opacity: 0.4;
  }

  .strip-tile.is-current {
    outline: 2px solid var(--color-text-primary);
  }

  .mark {
    position: absolute;
    /* Above the thumbnail's own layers. */
    z-index: 3;
    right: 0.25rem;
    bottom: 0.25rem;
    display: grid;
    place-items: center;
    width: 1.2rem;
    height: 1.2rem;
    border-radius: var(--radius-xs, 4px);
    background: var(--color-primary);
    color: var(--color-primary-foreground);
    pointer-events: none;
  }

  .mark.is-trashed {
    background: #351014;
    color: #ff9ba0;
  }

  .field {
    max-width: 24rem;
  }

  .actions {
    display: flex;
    gap: 0.5rem;
  }

  .actions :global(.action) {
    flex: 1 1 0;
    gap: 0.55rem;
    height: 3.25rem;
    border: 1px solid var(--color-border);
    border-radius: var(--radius-md, 10px);
  }

  .actions :global(.action.is-main) {
    border-color: transparent;
  }

  .deck-side {
    flex: 0 0 13.5rem;
    min-width: 0;
    padding: 0.85rem 0.6rem;
    border: 1px solid var(--color-border-subtle);
    border-radius: var(--radius-md, 10px);
    background: var(--color-surface-1);
  }

  h2 {
    margin: 0 0 0.5rem;
    padding-inline: 0.45rem;
    color: var(--color-text-muted);
    font-size: 0.8rem;
    font-weight: 500;
  }

  .rating-title {
    margin-top: 1rem;
  }

  .finished {
    display: flex;
    gap: 0.5rem;
  }

  @container (max-width: 1020px) {
    .deck {
      --review-chrome: 28rem;
    }

    .deck.has-field {
      --review-chrome: 33rem;
    }

    .deck-body {
      flex-direction: column;
      align-items: stretch;
    }

    .deck-main,
    .deck-side {
      display: contents;
    }

    .deck-side h2 {
      display: none;
    }

    .actions {
      order: 1;
    }

    .rating {
      order: 2;
    }
  }

  @container (max-width: 720px) {
    .deck {
      --review-chrome: 31rem;
    }

    .deck.has-field {
      --review-chrome: 36rem;
    }

    .deck-body {
      gap: 0.75rem;
    }

    /* The viewer, which opens from the photo, has the stars too. */
    .rating,
    .strip,
    .deck :global(kbd),
    .actions :global(.is-small > span) {
      display: none;
    }

    .field {
      max-width: none;
    }

    .actions :global(.action) {
      height: 3.75rem;
      border-radius: var(--radius-lg, 14px);
      font-size: 1rem;
    }

    .actions :global(.action.is-small) {
      flex: 0 0 3.75rem;
      padding: 0;
    }

    .actions :global(.action.is-main) {
      flex-grow: 1.4;
    }
  }
</style>
