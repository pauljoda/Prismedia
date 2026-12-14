<script lang="ts">
  import { Minus, Plus, Undo2 } from "@lucide/svelte";
  import { Button, Checkbox, ToggleButton } from "@prismedia/ui-svelte";
  import type { EntityCard } from "$lib/api/entities";
  import { fetchPhotoTags } from "$lib/api/photos";
  import StarRatingPicker from "$lib/components/StarRatingPicker.svelte";
  import { DateField, FormActions, TagSelect, type TagOption } from "$lib/components/forms";
  import { formatPhotoTime, formatShift, MAX_SHIFT_MINUTES } from "$lib/photos/photo-dates";
  import type { PhotoEdit, TagRow } from "$lib/photos/photo-edit.svelte";
  import { formatPlace } from "$lib/photos/photo-places";
  import { numberValue } from "$lib/utils/format";
  import PlaceField from "./PlaceField.svelte";

  /** Changes the tags, dates, place, and rating of the selected photos together. */
  interface Props {
    edit: PhotoEdit;
    hideNsfw: boolean | undefined;
    onClose: () => void;
    /** @param day Day the earliest photo moved to, when its date changed. */
    onSaved: (day: string | null) => void | Promise<void>;
    photos: readonly EntityCard[];
    /** Whether the viewer may only rate photos. */
    ratingOnly: boolean;
  }

  let { edit, hideNsfw, onClose, onSaved, photos, ratingOnly }: Props = $props();

  const READ_DELAY_MS = 200;
  const HOUR = 60;

  const id = $props.id();

  let options = $state.raw<TagOption[]>([]);
  let loadedTags = $state(false);
  /** The selection and shift that the summary describes. */
  let described = $state("");

  const ids = $derived(photos.map((photo) => photo.id));
  const idsKey = $derived(ids.join());
  const wanted = $derived(`${idsKey}|${edit.usesFileDates ? 0 : edit.shift}|${edit.version}`);
  const count = $derived(photos.length);
  const summary = $derived(edit.summary);
  const single = $derived(count === 1);
  const undated = $derived(summary ? summary.count - summary.datedCount : 0);
  const ready = $derived(count > 0 && (ratingOnly || (loadedTags && described === wanted)));
  const suggestion = $derived(edit.place || edit.usesFilePlaces ? null : summary?.suggestion ?? null);

  const ratings = $derived([...new Set(photos.map((photo) => numberValue(photo.rating) || null))]);
  const rating = $derived(edit.rating !== undefined ? edit.rating : ratings.length === 1 ? ratings[0] : null);

  $effect(() => {
    if (ratingOnly) return;
    const abort = new AbortController();
    fetchPhotoTags({ hideNsfw }, { signal: abort.signal })
      .then(({ tags }) => (options = tags.map(({ name, count }) => ({ name, count }))))
      // Without suggestions, tags can still be typed.
      .catch(() => undefined);
    return () => abort.abort();
  });

  $effect(() => {
    void idsKey;
    loadedTags = false;
    return read((signal) => edit.loadTags(ids, hideNsfw, signal), () => (loadedTags = true));
  });

  $effect(() => {
    const key = wanted;
    return read((signal) => edit.loadSummary(ids, hideNsfw, signal), () => (described = key));
  });

  /** Reads once the selection stayed the same for a moment. */
  function read(load: (signal: AbortSignal) => Promise<void>, onRead: () => void): (() => void) | undefined {
    if (ratingOnly || ids.length === 0) return;
    const abort = new AbortController();
    const timer = window.setTimeout(() => {
      load(abort.signal)
        .then(() => {
          if (!abort.signal.aborted) onRead();
        })
        .catch((cause: unknown) => {
          if (!abort.signal.aborted) edit.error = cause instanceof Error ? cause.message : String(cause);
        });
    }, READ_DELAY_MS);
    return () => {
      window.clearTimeout(timer);
      abort.abort();
    };
  }

  async function save() {
    const day = edit.usesFileDates || edit.firstTakenAt?.slice(0, 10) === summary?.firstTakenAt?.slice(0, 10)
      ? null
      : edit.firstTakenAt?.slice(0, 10) ?? null;
    if (await edit.apply(ids)) await onSaved(day);
  }

  function stateOf({ on }: TagRow): boolean | "mixed" {
    return on ?? "mixed";
  }
</script>

<div class="edit-form" role="group" aria-labelledby={`${id}-title`}>
  <h2 id={`${id}-title`}>Edit<span>{count.toLocaleString()} {single ? "photo" : "photos"}</span></h2>

  <div class="fields">
    {#if !ratingOnly}
      <section>
        <h3>Tags</h3>
        {#if edit.tagRows.length > 0}
          <ul>
            {#each edit.tagRows as tag (tag.name)}
              <li>
                <label>
                  <Checkbox
                    size="md"
                    checked={stateOf(tag) === true}
                    indeterminate={stateOf(tag) === "mixed"}
                    disabled={edit.saving}
                    onchange={() => edit.toggleTag(tag)}
                  />
                  <span class="tag-name">{tag.name}</span>
                  <span class="number">{tag.count.toLocaleString()} / {count.toLocaleString()}</span>
                </label>
              </li>
            {/each}
          </ul>
        {/if}
        <TagSelect
          placeholder="Add a tag"
          values={[]}
          options={options.filter((option) => !edit.tagRows.some((tag) => tag.on && tag.name === option.name))}
          disabled={edit.saving}
          onChange={(names) => names.forEach((name) => edit.addTag(name))}
        />
      </section>

      <section>
        <h3>Date and time{#if undated > 0 && undated < count}<span class="number">{undated.toLocaleString()} without</span>{/if}</h3>
        {#if summary?.firstTakenAt && edit.firstTakenAt}
          {#if !edit.usesFileDates}
            <div class="shift">
              <div class="stepper">
                <Button variant="ghost" size="icon" aria-label="One hour earlier" disabled={edit.saving || edit.shift - HOUR < -MAX_SHIFT_MINUTES} onclick={() => edit.moveDates(edit.shift - HOUR)}><Minus /></Button>
                <output aria-label="Shift">{formatShift(edit.shift)}</output>
                <Button variant="ghost" size="icon" aria-label="One hour later" disabled={edit.saving || edit.shift + HOUR > MAX_SHIFT_MINUTES} onclick={() => edit.moveDates(edit.shift + HOUR)}><Plus /></Button>
              </div>
              {#if edit.shift !== 0}
                <Button variant="ghost" size="icon" aria-label="Undo shift" title="Undo shift" disabled={edit.saving} onclick={() => edit.moveDates(0)}><Undo2 /></Button>
              {/if}
            </div>
            <DateField
              time
              label={single ? "Taken" : "First photo"}
              helper={edit.shift === 0 ? undefined : `Was ${formatPhotoTime(summary.firstTakenAt)}`}
              value={edit.firstTakenAt.slice(0, 16)}
              disabled={edit.saving}
              onChange={(value) => edit.setFirstTakenAt(value)}
            />
          {/if}
        {:else if summary && !edit.usesFileDates}
          <DateField time label="Taken" value={edit.takenAt?.slice(0, 16) ?? ""} disabled={edit.saving} onChange={(value) => (edit.takenAt = value ? `${value}:00` : null)} />
        {/if}
        {#if summary && summary.enteredDateCount > 0}
          <ToggleButton variant="outline" size="sm" disabled={edit.saving} bind:pressed={edit.usesFileDates}>Use the {single ? "date in its file" : "dates in their files"}</ToggleButton>
        {/if}
      </section>

      <section>
        {#if !edit.usesFilePlaces}
          <PlaceField
            disabled={edit.saving}
            note={summary && summary.placedCount > 0 && !single ? `${summary.placedCount.toLocaleString()} of ${summary.count.toLocaleString()} have one` : undefined}
            onChange={(place) => (edit.place = place)}
            value={edit.place}
          />
          {#if suggestion}
            <div class="suggestion">
              <span class="suggestion-text">
                <span class="suggestion-source">Suggested <span class="number">{suggestion.minutesApart.toLocaleString()} min apart</span></span>
                <span class="suggestion-name">{formatPlace(suggestion.place)}</span>
              </span>
              <Button variant="secondary" size="sm" disabled={edit.saving} onclick={() => (edit.place = suggestion.place)}>Use</Button>
            </div>
          {/if}
          {#if edit.place && edit.keepsPlaces}
            <label>
              <Checkbox size="md" checked={edit.replacesPlaces} disabled={edit.saving} onchange={(checked) => (edit.replacesPlaces = checked)} />
              Replace the {summary?.placedCount.toLocaleString()} existing
            </label>
          {/if}
        {:else}
          <h3>Place</h3>
        {/if}
        {#if summary && summary.enteredPlaceCount > 0}
          <ToggleButton variant="outline" size="sm" disabled={edit.saving} bind:pressed={edit.usesFilePlaces}>Use the {single ? "place in its file" : "places in their files"}</ToggleButton>
        {/if}
      </section>
    {/if}

    <section>
      <h3>Rating{#if edit.rating === undefined && ratings.length > 1}<span class="number">Mixed</span>{/if}</h3>
      <div class="stars">
        <StarRatingPicker value={rating} disabled={edit.saving || count === 0} ariaLabelPrefix="Rate" onChange={(value) => (edit.rating = value)} />
        {#if ratings.length > 1 && edit.rating !== null}
          <Button variant="ghost" size="sm" disabled={edit.saving} onclick={() => (edit.rating = null)}>Clear all</Button>
        {/if}
      </div>
    </section>
  </div>

  <FormActions
    fullWidth
    saveLabel={`Apply to ${count.toLocaleString()}`}
    onSave={save}
    onCancel={onClose}
    saving={edit.saving}
    saveDisabled={!ready || !edit.changed}
    error={edit.error}
  />
</div>

<style>
  .edit-form,
  .fields,
  section {
    display: flex;
    flex-direction: column;
    min-width: 0;
  }

  .edit-form,
  .fields {
    gap: 1.2rem;
    min-height: 0;
  }

  /* The fields scroll between the title and the buttons. They reach to the edge so that focus rings show. */
  .fields {
    margin: -0.4rem calc(-1 * var(--edit-padding));
    padding: 0.4rem var(--edit-padding);
    overflow-y: auto;
    overscroll-behavior: contain;
    scrollbar-width: thin;
  }

  .fields > section {
    flex: none;
  }

  section {
    align-items: stretch;
    gap: 0.6rem;
  }

  section > :global([data-slot="toggle"]) {
    align-self: flex-start;
  }

  h2,
  h3 {
    display: flex;
    align-items: baseline;
    gap: 0.6rem;
    margin: 0;
  }

  h2 {
    font-family: var(--font-heading, Geist, sans-serif);
    font-size: 1.1rem;
    font-weight: 600;
  }

  h3 {
    font-size: 0.85rem;
    font-weight: 500;
  }

  h2 span,
  .number {
    color: var(--color-text-muted);
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.75rem;
    font-weight: 400;
    white-space: nowrap;
  }

  h3 .number {
    margin-left: auto;
  }

  ul {
    max-height: 12rem;
    margin: 0;
    padding: 0;
    overflow-y: auto;
    list-style: none;
    scrollbar-width: thin;
  }

  label {
    display: flex;
    align-items: center;
    gap: 0.6rem;
    min-height: 2.1rem;
    font-size: 0.9rem;
    cursor: pointer;
  }

  .tag-name,
  .suggestion-name {
    flex: 1;
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .suggestion-text {
    display: grid;
    flex: 1;
    gap: 0.2rem;
    min-width: 0;
  }

  .suggestion-source {
    color: var(--color-text-muted);
    font-size: 0.75rem;
  }

  .shift,
  .stepper,
  .stars,
  .suggestion {
    display: flex;
    align-items: center;
  }

  .shift {
    gap: 0.35rem;
  }

  .stepper {
    flex: 1;
    justify-content: space-between;
    border: 1px solid var(--color-border);
    border-radius: var(--radius-sm, 6px);
  }

  output {
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.85rem;
  }

  .stars {
    justify-content: space-between;
    margin-left: -0.4rem;
  }

  .suggestion {
    gap: 0.6rem;
    padding: 0.4rem 0.4rem 0.4rem 0.7rem;
    border: 1px dashed var(--color-border-default);
    border-radius: var(--radius-sm, 6px);
    font-size: 0.85rem;
  }
</style>
